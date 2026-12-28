import AppKit
import Foundation
import Security
import SwiftUI

struct MuseWindow: Equatable, Sendable {
    let label: String
    let remaining: Int
    let resetsAt: Date?
}

struct MuseSummary: Equatable, Sendable {
    let tierName: String?
    let isActive: Bool
    let requirePayment: Bool
    let windows: [MuseWindow]
    var syncedAt: Date? = nil
}

enum MuseStatus: Equatable, Sendable {
    case stale(Date?)
    case disconnected
    case connecting(userCode: String?, verificationURL: URL?)
    case loading
    case expired
    case unavailable
    case ready(MuseSummary)
}

private struct MuseCredentials: Codable, Sendable {
    var accessToken: String
    var refreshToken: String?
    var expiresAt: Date?
}

private final class MuseNoRedirect: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

actor MuseQuotaService {
    private let keychainService = "app.codex-meter.muse"
    private let clientID = "1031625952748946"
    private let deviceAuthURL = URL(string: "https://auth.meta.com/oidc/device/authorization/")!
    private let deviceTokenURL = URL(string: "https://auth.meta.com/oidc/device/token/")!
    private let keyEndpointURL = URL(string: "https://api.meta.ai/muse-code/key")!

    enum Failure: Error {
        case response
        case keychain
        case login
        case expired
    }

    private struct DeviceAuthResponse: Decodable {
        let device_code: String
        let user_code: String?
        let verification_uri: String?
        let verification_uri_complete: String?
        let interval: Double?
        let expires_in: Double?
    }

    private struct TokenResponse: Decodable {
        let access_token: String?
        let refresh_token: String?
        let expires_in: Double?
        let error: String?
    }

    private struct KeyResponse: Decodable {
        struct Usage: Decodable {
            struct Bucket: Decodable {
                let used_percent: Double?
                let window_duration_mins: Int?
                let resets_at: Double?
            }
            let window: Bucket?
            let weekly: Bucket?
        }
        let require_payment: Bool?
        let is_subs_active: Bool?
        let subs_tier_name: String?
        let subs_usage: Usage?
    }

    private func query() -> [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: keychainService,
            kSecAttrAccount as String: "default"
        ]
    }

    private func load() throws -> MuseCredentials? {
        var q = query()
        q[kSecReturnData as String] = true
        q[kSecMatchLimit as String] = kSecMatchLimitOne
        var item: CFTypeRef?
        let status = SecItemCopyMatching(q as CFDictionary, &item)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = item as? Data else { throw Failure.keychain }
        return try JSONDecoder().decode(MuseCredentials.self, from: data)
    }

    private func save(_ credentials: MuseCredentials) throws {
        let data = try JSONEncoder().encode(credentials)
        let q = query()
        let status = SecItemUpdate(q as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        if status == errSecItemNotFound {
            var add = q
            add[kSecValueData as String] = data
            add[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            guard SecItemAdd(add as CFDictionary, nil) == errSecSuccess else { throw Failure.keychain }
        } else if status != errSecSuccess {
            throw Failure.keychain
        }
    }

    func disconnect() throws {
        let status = SecItemDelete(query() as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw Failure.keychain }
    }

    private func send(
        url: URL,
        body: Data,
        contentType: String,
        headers: [String: String] = [:],
        allowErrorStatuses: Set<Int> = []
    ) async throws -> (Data, Int) {
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        request.httpMethod = "POST"
        request.setValue(contentType, forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("1.0.0", forHTTPHeaderField: "x-api-version")
        for (key, value) in headers {
            request.setValue(value, forHTTPHeaderField: key)
        }
        request.httpBody = body

        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.urlCache = nil
        let session = URLSession(configuration: config, delegate: MuseNoRedirect(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }

        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse, data.count <= 1_000_000 else { throw Failure.response }
        if http.statusCode == 401 || http.statusCode == 403 { throw Failure.expired }
        if http.statusCode == 200 || allowErrorStatuses.contains(http.statusCode) {
            return (data, http.statusCode)
        }
        throw Failure.response
    }

    static func formBody(_ items: [(String, String)]) -> Data {
        var components = URLComponents()
        components.queryItems = items.map { URLQueryItem(name: $0.0, value: $0.1) }
        return Data((components.percentEncodedQuery ?? "").utf8)
    }

    static func isTrustedVerificationURL(_ url: URL) -> Bool {
        guard url.scheme?.lowercased() == "https",
              url.user == nil, url.password == nil,
              url.port == nil || url.port == 443,
              let host = url.host?.lowercased() else {
            return false
        }
        return host == "meta.com" || host.hasSuffix(".meta.com")
            || host == "meta.ai" || host.hasSuffix(".meta.ai")
    }

    func beginLogin() async throws -> (deviceCode: String, userCode: String?, verificationURL: URL, interval: TimeInterval) {
        let (data, _) = try await send(
            url: deviceAuthURL,
            body: Self.formBody([("client_id", clientID)]),
            contentType: "application/x-www-form-urlencoded"
        )
        let auth = try JSONDecoder().decode(DeviceAuthResponse.self, from: data)
        guard !auth.device_code.isEmpty,
              let rawURL = auth.verification_uri_complete ?? auth.verification_uri,
              let url = URL(string: rawURL),
              Self.isTrustedVerificationURL(url) else {
            throw Failure.login
        }
        let interval = max(2, min(auth.interval ?? 5, 30))
        return (auth.device_code, auth.user_code, url, interval)
    }

    func completeLogin(deviceCode: String, interval: TimeInterval) async throws {
        var pollSeconds = interval
        for _ in 0..<90 {
            try Task.checkCancellation()
            let (data, statusCode) = try await send(
                url: deviceTokenURL,
                body: Self.formBody([
                    ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
                    ("client_id", clientID),
                    ("device_code", deviceCode)
                ]),
                contentType: "application/x-www-form-urlencoded",
                allowErrorStatuses: [400]
            )
            let token = try JSONDecoder().decode(TokenResponse.self, from: data)
            if statusCode == 200, let access = token.access_token, !access.isEmpty {
                let expiresAt = token.expires_in.flatMap { $0 > 0 ? Date().addingTimeInterval($0) : nil }
                try save(MuseCredentials(accessToken: access, refreshToken: token.refresh_token, expiresAt: expiresAt))
                return
            }
            switch token.error {
            case "authorization_pending", nil:
                break
            case "slow_down":
                pollSeconds = min(pollSeconds + 5, 30)
            default:
                throw Failure.login
            }
            try await Task.sleep(for: .seconds(pollSeconds))
        }
        throw Failure.login
    }

    static func normalizeToken(_ raw: String) -> String? {
        var trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.lowercased().hasPrefix("bearer ") {
            trimmed = String(trimmed.dropFirst(7)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        guard !trimmed.isEmpty,
              trimmed.count <= 4096,
              trimmed.rangeOfCharacter(from: .whitespacesAndNewlines) == nil else {
            return nil
        }
        return trimmed
    }

    func connectWithManualToken(_ rawToken: String) async throws -> MuseSummary {
        guard let token = Self.normalizeToken(rawToken) else { throw Failure.login }
        let (data, _) = try await send(
            url: keyEndpointURL,
            body: Data(#"{"onboard":false}"#.utf8),
            contentType: "application/json",
            headers: ["Authorization": "Bearer " + token]
        )
        let summary = try Self.parseSummary(data)
        try save(MuseCredentials(accessToken: token, refreshToken: nil, expiresAt: nil))
        return summary
    }

    // Muse 个人版没有公开用量 API。奶蛙（用户的 Muse）每小时把用量写到这个本地文件，优先读它。
    static var localUsageFileURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Documents/ChatGPT/Codex meter/muse-usage.json")
    }

    private struct LocalUsage: Decodable {
        let updated_at: String?
        let plan: String?
        let weekly_used_percent: Double?
        let weekly_resets_at: String?
        let extra_tokens_remaining: Double?
        let extra_used_percent: Double?
    }

    static func localStatus(_ data: Data, now: Date = Date()) -> MuseStatus {
        guard let usage = try? JSONDecoder().decode(LocalUsage.self, from: data),
              let used = usage.weekly_used_percent, used.isFinite, (0...100).contains(used) else {
            return .stale(nil)
        }
        let formatter = ISO8601DateFormatter()
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions.insert(.withFractionalSeconds)
        func date(_ text: String) -> Date? {
            formatter.date(from: text) ?? fractional.date(from: text)
        }
        let reset = usage.weekly_resets_at.flatMap(date)
        guard let updated = usage.updated_at.flatMap(date),
              (-300...7200).contains(now.timeIntervalSince(updated)),
              usage.weekly_resets_at == nil || reset.map({ $0 > now }) == true else {
            return .stale(usage.updated_at.flatMap(date))
        }
        var tier = usage.plan == "free" ? "Muse 免费版" : (usage.plan ?? "Muse")
        if let extra = usage.extra_tokens_remaining, extra >= 0 {
            let yi = extra / 100_000_000
            tier += String(format: " · 额外额度剩余 %.4g 亿词元", yi)
        }
        return .ready(MuseSummary(
            tierName: tier,
            isActive: true,
            requirePayment: false,
            windows: [MuseWindow(
                label: "周",
                remaining: max(0, min(100, 100 - Int(used.rounded()))),
                resetsAt: reset
            )],
            syncedAt: updated
        ))
    }

    func fetch() async -> MuseStatus {
        let local = (try? Data(contentsOf: Self.localUsageFileURL)).map { Self.localStatus($0) }
        if let local, case .ready = local { return local }
        do {
            guard var credentials = try load() else { return local ?? .disconnected }
            if let expiry = credentials.expiresAt, expiry.timeIntervalSinceNow < 60 {
                guard let refresh = credentials.refreshToken, !refresh.isEmpty else { throw Failure.expired }
                let (refreshData, statusCode) = try await send(
                    url: deviceTokenURL,
                    body: Self.formBody([
                        ("grant_type", "refresh_token"),
                        ("client_id", clientID),
                        ("refresh_token", refresh)
                    ]),
                    contentType: "application/x-www-form-urlencoded",
                    allowErrorStatuses: [400]
                )
                guard statusCode == 200 else { throw Failure.expired }
                let token = try JSONDecoder().decode(TokenResponse.self, from: refreshData)
                guard let access = token.access_token, !access.isEmpty else { throw Failure.expired }
                credentials.accessToken = access
                credentials.refreshToken = token.refresh_token ?? refresh
                credentials.expiresAt = token.expires_in.flatMap { $0 > 0 ? Date().addingTimeInterval($0) : nil }
                try Task.checkCancellation()
                try save(credentials)
            }

            let (data, _) = try await send(
                url: keyEndpointURL,
                body: Data(#"{"onboard":false}"#.utf8),
                contentType: "application/json",
                headers: ["Authorization": "Bearer " + credentials.accessToken]
            )
            return .ready(try Self.parseSummary(data))
        } catch Failure.expired {
            return .expired
        } catch {
            return .unavailable
        }
    }

    static func parseSummary(_ data: Data) throws -> MuseSummary {
        let response = try JSONDecoder().decode(KeyResponse.self, from: data)
        var windows: [MuseWindow] = []
        if let window = response.subs_usage?.window,
           let used = window.used_percent, used.isFinite, (0...100).contains(used) {
            let label = windowLabel(minutes: window.window_duration_mins ?? 300, defaultLabel: "5 小时")
            windows.append(MuseWindow(
                label: label,
                remaining: max(0, min(100, 100 - Int(used.rounded()))),
                resetsAt: resetDate(from: window.resets_at)
            ))
        }
        if let weekly = response.subs_usage?.weekly,
           let used = weekly.used_percent, used.isFinite, (0...100).contains(used) {
            let label = windowLabel(minutes: weekly.window_duration_mins ?? 10_080, defaultLabel: "周")
            windows.append(MuseWindow(
                label: label,
                remaining: max(0, min(100, 100 - Int(used.rounded()))),
                resetsAt: resetDate(from: weekly.resets_at)
            ))
        }
        let tier = response.subs_tier_name?.trimmingCharacters(in: .whitespacesAndNewlines)
        return MuseSummary(
            tierName: tier?.isEmpty == true ? nil : tier,
            isActive: response.is_subs_active ?? (!windows.isEmpty),
            requirePayment: response.require_payment ?? false,
            windows: windows
        )
    }

    private static func windowLabel(minutes: Int, defaultLabel: String) -> String {
        switch minutes {
        case 300: "5 小时"
        case 10_080: "周"
        case let value where value > 0 && value % 1_440 == 0: "\(value / 1_440) 天"
        case let value where value > 0 && value % 60 == 0: "\(value / 60) 小时"
        default: defaultLabel
        }
    }

    private static func resetDate(from epoch: Double?) -> Date? {
        guard let epoch, epoch.isFinite, epoch > 0 else { return nil }
        let seconds = epoch > 10_000_000_000 ? epoch / 1000.0 : epoch
        guard (0...253_402_300_799).contains(seconds) else { return nil }
        return Date(timeIntervalSince1970: seconds)
    }
}

struct MuseQuotaView: View {
    let status: MuseStatus
    let connect: () -> Void
    let connectWithToken: (String) -> Void
    let disconnect: () -> Void

    @State private var showingTokenInput = false
    @State private var tokenInput = ""
    @State private var copiedLink = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Text("Muse").fontWeight(.semibold)
                Spacer()
                switch status {
                case let .ready(summary) where summary.syncedAt != nil:
                    if let date = summary.syncedAt {
                        Text("文件同步 \(date.formatted(date: .abbreviated, time: .shortened))")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                case .stale, .disconnected:
                    Button("输入 Token") {
                        showingTokenInput.toggle()
                    }
                    Button("连接", action: connect)
                case .connecting:
                    Text("等待授权…").foregroundStyle(.secondary)
                    Button("取消", action: disconnect)
                case .expired, .unavailable:
                    Button("输入 Token") {
                        showingTokenInput.toggle()
                    }
                    Button("断开", action: disconnect)
                default:
                    Button("断开", action: disconnect)
                }
            }
            if showingTokenInput {
                HStack(spacing: 6) {
                    SecureField("粘贴 dca: Token 或 API Key", text: $tokenInput)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(size: 11))
                    Button("确认") {
                        let value = tokenInput
                        tokenInput = ""
                        showingTokenInput = false
                        connectWithToken(value)
                    }
                    .disabled(tokenInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
            }
            switch status {
            case let .stale(date):
                Text(date.map { "个人版数据已过期，上次同步 \($0.formatted(date: .abbreviated, time: .shortened))" }
                     ?? "个人版同步文件无效，请检查用量和更新时间")
                    .foregroundStyle(.orange)
                Text("请更新 muse-usage.json。登录仅用于 Muse Code。")
                    .font(.caption).foregroundStyle(.secondary)
            case .disconnected:
                Text("网页授权或粘贴 Token 后查询 Muse Code 额度，凭据保存在钥匙串")
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case let .connecting(userCode, verificationURL):
                VStack(alignment: .leading, spacing: 3) {
                    HStack {
                        Text("请在浏览器中完成 Meta Muse 授权")
                            .foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                        Spacer()
                        if let verificationURL {
                            Button(copiedLink ? "已复制" : "复制链接") {
                                NSPasteboard.general.clearContents()
                                NSPasteboard.general.setString(verificationURL.absoluteString, forType: .string)
                                copiedLink = true
                            }
                            .font(.system(size: 11))
                        }
                    }
                    if let userCode, !userCode.isEmpty {
                        Text("授权码：\(userCode)")
                            .font(.system(size: 11, weight: .semibold, design: .monospaced))
                    }
                    Text("若网页提示 Token exchange failed，请切换美区节点或用无痕窗口打开链接，也可取消后点击「输入 Token」。")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            case .loading:
                Text("正在读取额度…").foregroundStyle(.secondary)
            case .expired:
                Text("登录已过期，请断开后重新连接或输入新 Token")
                    .foregroundStyle(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            case .unavailable:
                Text("连接失败或网页未完成授权，可切换美区节点重试或点击「输入 Token」")
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case let .ready(summary):
                VStack(alignment: .leading, spacing: 4) {
                    if summary.syncedAt == nil { Text("Muse Code").font(.caption) }
                    if let tier = summary.tierName {
                        Text(tier)
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                    if summary.requirePayment {
                        Text("当前账户需要完成付款方式设置")
                            .font(.system(size: 11))
                            .foregroundStyle(.orange)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    if summary.windows.isEmpty {
                        Text(summary.isActive ? "订阅已激活，暂无使用记录" : "当前未激活 Muse 订阅")
                            .foregroundStyle(.secondary)
                    } else {
                        ForEach(Array(summary.windows.enumerated()), id: \.offset) { _, window in
                            VStack(alignment: .leading, spacing: 1) {
                                HStack {
                                    Text("\(window.label)额度")
                                    Spacer()
                                    Text("\(window.remaining)% 剩余").monospacedDigit()
                                }
                                if let reset = window.resetsAt {
                                    Text(reset <= Date()
                                        ? "恢复时间已到，等待服务刷新"
                                        : "恢复：\(reset.formatted(date: .abbreviated, time: .shortened))")
                                        .font(.system(size: 11))
                                        .foregroundStyle(.secondary)
                                }
                            }
                        }
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .font(.system(size: 12))
    }
}
