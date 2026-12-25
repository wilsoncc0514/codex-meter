import AppKit
import Foundation
import Security
import SwiftUI

struct WorkBuddyBalance: Equatable, Sendable {
    let remaining: Double
    let total: Double?
    let cycleEnd: Date?
    let packageName: String?

    init(remaining: Double, total: Double?, cycleEnd: Date? = nil, packageName: String? = nil) {
        self.remaining = remaining
        self.total = total
        self.cycleEnd = cycleEnd
        self.packageName = packageName
    }
}

enum WorkBuddyStatus: Equatable, Sendable {
    case disconnected, connecting, loading, expired, unavailable, ready(WorkBuddyBalance)
}

private struct WorkBuddyCredentials: Codable, Sendable {
    var accessToken: String
    var refreshToken: String?
    var expiresAt: Date?
    var uid: String?
    var domain: String?
}

private final class WorkBuddyNoRedirect: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

actor WorkBuddyQuotaService {
    private let keychainService = "app.codex-meter.workbuddy"
    private let base = "https://copilot.tencent.com"
    private enum Failure: Error { case response, keychain, login, expired }
    private struct Envelope<T: Decodable>: Decodable { let code: Int; let data: T? }
    private struct Login: Decodable { let state: String; let authUrl: String }
    private struct Token: Decodable { let accessToken: String; let refreshToken: String?; let expiresIn: Double?; let domain: String?; let uid: String? }
    private struct AccountEnvelope: Decodable { let code: Int; let data: Account? }
    private struct Account: Decodable { let uid: String?; let userId: String? }
    private struct FlexibleNumber: Decodable {
        let value: Double
        init(from decoder: Decoder) throws {
            let container = try decoder.singleValueContainer()
            if let number = try? container.decode(Double.self) { value = number; return }
            let text = try container.decode(String.self)
            guard let number = Double(text), number.isFinite else { throw Failure.response }
            value = number
        }
    }
    private struct FlexibleDate: Decodable {
        let value: Date?
        init(from decoder: Decoder) throws {
            let container = try decoder.singleValueContainer()
            if container.decodeNil() { value = nil; return }
            if let seconds = try? container.decode(Double.self), seconds.isFinite, seconds > 0 {
                let normalized = seconds > 10_000_000_000 ? seconds / 1000.0 : seconds
                value = (0...253_402_300_799).contains(normalized) ? Date(timeIntervalSince1970: normalized) : nil
                return
            }
            if let text = try? container.decode(String.self) {
                let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
                if trimmed.isEmpty { value = nil; return }
                if let seconds = Double(trimmed), seconds.isFinite, seconds > 0 {
                    let normalized = seconds > 10_000_000_000 ? seconds / 1000.0 : seconds
                    value = (0...253_402_300_799).contains(normalized) ? Date(timeIntervalSince1970: normalized) : nil
                    return
                }
                let fractional = ISO8601DateFormatter()
                fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
                let standard = ISO8601DateFormatter()
                if let date = fractional.date(from: trimmed) ?? standard.date(from: trimmed) {
                    value = date
                    return
                }
                let df = DateFormatter()
                df.locale = Locale(identifier: "en_US_POSIX")
                df.dateFormat = "yyyy-MM-dd HH:mm:ss"
                value = df.date(from: trimmed)
                return
            }
            value = nil
        }
    }
    private struct Summary: Decodable {
        struct Package: Decodable {
            let PackageName: String?
            let CycleRemainCapacity: FlexibleNumber?
            let CycleTotalCapacity: FlexibleNumber?
            let CycleFrozenCapacity: FlexibleNumber?
            let CycleEndTime: FlexibleDate?
            let ExpireTime: FlexibleDate?
            let CapacityUnit: String?
        }
        let Packages: [Package]?
        let TotalCredits: FlexibleNumber?
    }

    private func query() -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: keychainService,
         kSecAttrAccount as String: "default"]
    }
    private func load() throws -> WorkBuddyCredentials? {
        var q = query(); q[kSecReturnData as String] = true; q[kSecMatchLimit as String] = kSecMatchLimitOne
        var item: CFTypeRef?
        let status = SecItemCopyMatching(q as CFDictionary, &item)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = item as? Data else { throw Failure.keychain }
        return try JSONDecoder().decode(WorkBuddyCredentials.self, from: data)
    }
    private func save(_ credentials: WorkBuddyCredentials) throws {
        let data = try JSONEncoder().encode(credentials)
        let q = query()
        let status = SecItemUpdate(q as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        if status == errSecItemNotFound {
            var add = q; add[kSecValueData as String] = data
            add[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            guard SecItemAdd(add as CFDictionary, nil) == errSecSuccess else { throw Failure.keychain }
        } else if status != errSecSuccess { throw Failure.keychain }
    }
    func disconnect() throws {
        let status = SecItemDelete(query() as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw Failure.keychain }
    }
    private func request(_ path: String, post: Bool = false, headers: [String: String] = [:]) async throws -> Data {
        guard let url = URL(string: base + path) else { throw Failure.response }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        request.httpMethod = post ? "POST" : "GET"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("WorkBuddy/5.9.3", forHTTPHeaderField: "User-Agent")
        for (key, value) in headers { request.setValue(value, forHTTPHeaderField: key) }
        if post { request.httpBody = Data("{}".utf8) }
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false; config.urlCache = nil
        let session = URLSession(configuration: config, delegate: WorkBuddyNoRedirect(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse, data.count <= 1_000_000 else { throw Failure.response }
        if http.statusCode == 401 || http.statusCode == 403 { throw Failure.expired }
        guard http.statusCode == 200 else { throw Failure.response }
        return data
    }
    func beginLogin() async throws -> (String, URL) {
        let data = try await request("/v2/plugin/auth/state?platform=workbuddy", post: true,
                                     headers: ["x-no-authorization": "true", "x-no-user-id": "true", "x-no-enterprise-id": "true", "x-no-department-info": "true"])
        let response = try JSONDecoder().decode(Envelope<Login>.self, from: data)
        guard response.code == 0, let login = response.data, !login.state.isEmpty,
              var components = URLComponents(string: login.authUrl), components.scheme == "https",
              components.host?.lowercased() == "www.workbuddy.cn", components.user == nil, components.password == nil,
              components.port == nil || components.port == 443 else { throw Failure.login }
        var items = components.queryItems ?? []
        items.removeAll { $0.name == "version" || $0.name == "loginSessionId" }
        items.append(URLQueryItem(name: "version", value: "5.9.3"))
        items.append(URLQueryItem(name: "loginSessionId", value: UUID().uuidString.replacingOccurrences(of: "-", with: "")))
        components.queryItems = items
        guard let url = components.url else { throw Failure.login }
        return (login.state, url)
    }
    func completeLogin(state: String) async throws {
        var query = URLComponents(); query.queryItems = [URLQueryItem(name: "state", value: state)]
        guard let encoded = query.percentEncodedQuery else { throw Failure.login }
        for _ in 0..<90 {
            try Task.checkCancellation()
            let data = try await request("/v2/plugin/auth/token?" + encoded)
            let envelope = try JSONDecoder().decode(Envelope<Token>.self, from: data)
            if envelope.code == 0, let token = envelope.data {
                let domain = token.domain ?? "www.workbuddy.cn"
                let accountData = try? await request("/v2/plugin/login/account?" + encoded, headers: ["Authorization": "Bearer " + token.accessToken, "x-domain": domain, "x-no-user-id": "true", "x-no-enterprise-id": "true"])
                let account = accountData.flatMap { try? JSONDecoder().decode(AccountEnvelope.self, from: $0) }
                try Task.checkCancellation()
                let credentials = WorkBuddyCredentials(accessToken: token.accessToken, refreshToken: token.refreshToken,
                    expiresAt: token.expiresIn.flatMap { $0 > 0 ? Date().addingTimeInterval($0) : nil }, uid: account?.data?.uid ?? account?.data?.userId ?? token.uid, domain: domain)
                try save(credentials)
                return
            }
            guard envelope.code == 11217 || envelope.code == 0 else { throw Failure.login }
            try await Task.sleep(for: .seconds(2))
        }
        throw Failure.login
    }
    func fetch() async -> WorkBuddyStatus {
        do {
            guard var credentials = try load() else { return .disconnected }
            if let expiry = credentials.expiresAt, expiry.timeIntervalSinceNow < 60 {
                guard let refresh = credentials.refreshToken, !refresh.isEmpty else { throw Failure.expired }
                let data = try await request("/v2/plugin/auth/token/refresh", post: true, headers: ["x-refresh-token": refresh, "x-auth-refresh-source": "plugin", "x-domain": credentials.domain ?? "www.workbuddy.cn"])
                let envelope = try JSONDecoder().decode(Envelope<Token>.self, from: data)
                guard envelope.code == 0, let token = envelope.data else { throw Failure.expired }
                credentials.accessToken = token.accessToken
                credentials.refreshToken = token.refreshToken ?? refresh
                credentials.expiresAt = token.expiresIn.flatMap { $0 > 0 ? Date().addingTimeInterval($0) : nil }
                credentials.domain = token.domain ?? credentials.domain
                try Task.checkCancellation()
                try save(credentials)
            }
            let data = try await request("/billing/meter/get-user-resource-summary", post: true, headers: ["Authorization": "Bearer " + credentials.accessToken, "x-user-id": credentials.uid ?? "", "x-domain": credentials.domain ?? "www.workbuddy.cn", "x-product": "SaaS", "x-ide-type": "WorkBuddy"])
            return .ready(try Self.parseSummary(data))
        } catch Failure.expired {
            return .expired
        } catch {
            return .unavailable
        }
    }
    static func parseSummary(_ data: Data, now: Date = Date()) throws -> WorkBuddyBalance {
        let response = try JSONDecoder().decode(Envelope<Summary>.self, from: data)
        guard response.code == 0, let summary = response.data else { throw Failure.response }
        let creditPackages = summary.Packages?.filter {
            $0.CapacityUnit == nil || $0.CapacityUnit?.lowercased() == "credits"
        }
        let packages = try creditPackages?.map { item -> (Double, Double) in
            guard let remaining = item.CycleRemainCapacity?.value, let total = item.CycleTotalCapacity?.value else { throw Failure.response }
            return (remaining, total)
        }
        if let packages, packages.isEmpty, summary.Packages?.isEmpty == false { throw Failure.response }
        let dates = (creditPackages ?? []).compactMap { $0.CycleEndTime?.value ?? $0.ExpireTime?.value }
        let cycleEnd = dates.filter { $0 > now }.min() ?? dates.max()
        let packageName = creditPackages?.compactMap { $0.PackageName?.trimmingCharacters(in: .whitespacesAndNewlines) }
            .first { !$0.isEmpty }
        return try balance(packages: packages, totalCredits: summary.TotalCredits?.value,
                           cycleEnd: cycleEnd, packageName: packageName)
    }
    static func balance(packages: [(Double, Double)]?, totalCredits: Double?,
                        cycleEnd: Date? = nil, packageName: String? = nil) throws -> WorkBuddyBalance {
        if let packages, !packages.isEmpty {
            guard packages.allSatisfy({ $0.0.isFinite && $0.1.isFinite && $0.0 >= 0 && $0.1 >= 0 }) else { throw Failure.response }
            let remaining = packages.reduce(0) { $0 + $1.0 }
            let total = packages.reduce(0) { $0 + $1.1 }
            guard remaining.isFinite, total.isFinite else { throw Failure.response }
            if total > 0 { return WorkBuddyBalance(remaining: remaining, total: total, cycleEnd: cycleEnd, packageName: packageName) }
        }
        guard let totalCredits, totalCredits.isFinite, totalCredits >= 0 else { throw Failure.response }
        return WorkBuddyBalance(remaining: totalCredits, total: nil, cycleEnd: cycleEnd, packageName: packageName)
    }
}

struct WorkBuddyQuotaView: View {
    let status: WorkBuddyStatus
    let connect: () -> Void
    let disconnect: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("WorkBuddy").fontWeight(.semibold)
                Spacer()
                switch status {
                case .disconnected: Button("连接", action: connect)
                case .connecting: Text("等待登录…").foregroundStyle(.secondary); Button("取消", action: disconnect)
                default: Button("断开", action: disconnect)
                }
            }
            switch status {
            case .disconnected:
                Text("网页登录后直连 WorkBuddy 查询积分，凭据保存在钥匙串")
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case .connecting:
                Text("请在浏览器中完成 WorkBuddy 登录")
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case .loading:
                Text("正在读取积分…")
                    .foregroundStyle(.secondary)
            case .expired:
                Text("登录已过期，请断开后重新连接")
                    .foregroundStyle(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            case .unavailable:
                Text("积分暂不可用，可断开后重新连接")
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case .ready(let balance):
                VStack(alignment: .leading, spacing: 2) {
                    HStack {
                        Text(balance.packageName.map { "剩余积分 · \($0)" } ?? "剩余积分")
                            .lineLimit(1)
                        Spacer()
                        if let total = balance.total {
                            Text("\(balance.remaining, format: .number.precision(.fractionLength(0...2))) / \(total, format: .number.precision(.fractionLength(0...2)))").monospacedDigit()
                        } else { Text(balance.remaining, format: .number.precision(.fractionLength(0...2))).monospacedDigit() }
                    }
                    if let cycleEnd = balance.cycleEnd {
                        Text(cycleEnd <= Date()
                            ? "周期已到期，请刷新确认"
                            : "周期到期：\(cycleEnd.formatted(date: .abbreviated, time: .shortened))")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .font(.system(size: 12))
    }
}
