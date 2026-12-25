import Darwin
import Foundation
import SwiftUI

struct AntigravityWindow: Equatable, Sendable {
    let group: String
    let window: String
    let remaining: Int
    let reset: Date?
}

enum AntigravityStatus: Equatable, Sendable {
    case loading
    case unavailable
    case ready([AntigravityWindow])
}

enum AntigravitySource: Equatable, Sendable {
    case summary
    case userStatusFallback
    case unavailable
}

struct AntigravityFetchResult: Equatable, Sendable {
    let status: AntigravityStatus
    let source: AntigravitySource
    let hasRunningDaemon: Bool
}

private final class NoRedirect: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

actor AntigravityQuotaService {
    struct Endpoint: Decodable, Equatable, Sendable {
        let pid: Int32?
        let httpPort: Int?
        let csrfToken: String?
    }
    private struct Response: Decodable {
        struct Body: Decodable { let groups: [Group]? }
        let response: Body?
        let groups: [Group]?
    }
    private struct Group: Decodable {
        let displayName: String?
        let buckets: [Bucket]?
    }
    private struct Bucket: Decodable {
        let bucketId: String?
        let displayName: String?
        let window: String?
        let remainingFraction: Double?
        let remainingAmount: FlexibleInt64?
        let resetTime: String?
        let disabled: Bool?
    }
    private struct FlexibleInt64: Decodable {
        let value: Int64
        init(from decoder: Decoder) throws {
            let container = try decoder.singleValueContainer()
            if let number = try? container.decode(Int64.self) { value = number; return }
            let text = try container.decode(String.self)
            guard let number = Int64(text) else {
                throw DecodingError.dataCorruptedError(in: container, debugDescription: "Invalid int64")
            }
            value = number
        }
    }
    private struct UserStatusResponse: Decodable {
        struct Status: Decodable {
            struct ConfigData: Decodable {
                struct Config: Decodable {
                    struct ModelOrAlias: Decodable { let model: String? }
                    struct Quota: Decodable {
                        let remainingFraction: Double?
                        let resetTime: String?
                        let disabled: Bool?
                    }
                    let label: String?
                    let modelId: String?
                    let modelOrAlias: ModelOrAlias?
                    let quotaInfo: Quota?
                }
                let clientModelConfigs: [Config]?
            }
            let cascadeModelConfigData: ConfigData?
        }
        let userStatus: Status?
    }

    typealias Transport = @Sendable (URLRequest) async throws -> (Data, Int)

    static func parse(_ data: Data) throws -> [AntigravityWindow] {
        let response = try JSONDecoder().decode(Response.self, from: data)
        let groups = response.response?.groups ?? response.groups ?? []
        let dateFormatter = ISO8601DateFormatter()
        dateFormatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let fallback = ISO8601DateFormatter()
        let result = groups.prefix(20).flatMap { group in
            let parsed = (group.buckets ?? []).prefix(20).compactMap { bucket -> AntigravityWindow? in
                guard bucket.disabled != true,
                      let window = resolvedWindow(for: bucket) else { return nil }
                let reset = bucket.resetTime.flatMap { dateFormatter.date(from: $0) ?? fallback.date(from: $0) }
                let fraction: Double
                if let explicitFraction = bucket.remainingFraction {
                    guard explicitFraction.isFinite, (0...1).contains(explicitFraction) else { return nil }
                    fraction = explicitFraction
                } else if reset != nil || bucket.remainingAmount?.value == 0 {
                    // Proto3 JSON omits 0.0 default values when a bucket is exhausted.
                    fraction = 0
                } else {
                    return nil
                }
                return AntigravityWindow(group: String((group.displayName ?? "模型额度").prefix(80)),
                                         window: String(window.prefix(40)),
                                         remaining: Int((fraction * 100).rounded()), reset: reset)
            }
            return parsed.enumerated().sorted { lhs, rhs in
                let lRank = windowSortRank(lhs.element.window)
                let rRank = windowSortRank(rhs.element.window)
                return lRank != rRank ? lRank < rRank : lhs.offset < rhs.offset
            }.map(\.element)
        }
        return result
    }

    private static func windowSortRank(_ window: String) -> Int {
        switch window.lowercased() {
        case "5h": 0
        case "weekly": 1
        default: 2
        }
    }

    private static func resolvedWindow(for bucket: Bucket) -> String? {
        if let window = bucket.window?.trimmingCharacters(in: .whitespacesAndNewlines), !window.isEmpty {
            return window
        }
        let hints = [bucket.bucketId, bucket.displayName].compactMap {
            $0?.trimmingCharacters(in: .whitespacesAndNewlines)
        }.filter { !$0.isEmpty }
        for hint in hints {
            let lower = hint.lowercased()
            if lower.contains("5h") || lower.contains("five hour") || lower.contains("five_hour") {
                return "5h"
            }
            if lower.contains("weekly") {
                return "weekly"
            }
        }
        return bucket.displayName?.trimmingCharacters(in: .whitespacesAndNewlines).nilIfEmpty
    }

    static func parseUserStatus(_ data: Data) throws -> [AntigravityWindow] {
        let response = try JSONDecoder().decode(UserStatusResponse.self, from: data)
        let formatter = ISO8601DateFormatter()
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]

        struct RawModelItem {
            let name: String
            let family: String
            let remaining: Int
            let reset: Date?
        }

        let rawItems: [RawModelItem] = (response.userStatus?.cascadeModelConfigData?.clientModelConfigs ?? [])
            .prefix(50)
            .compactMap { config in
                guard let quota = config.quotaInfo, quota.disabled != true,
                      let fraction = quota.remainingFraction, fraction.isFinite, (0...1).contains(fraction),
                      let name = config.label ?? config.modelId ?? config.modelOrAlias?.model, !name.isEmpty else {
                    return nil
                }
                let trimmed = String(name.prefix(80))
                let reset = quota.resetTime.flatMap { fractional.date(from: $0) ?? formatter.date(from: $0) }
                let remaining = Int((fraction * 100).rounded())
                return RawModelItem(
                    name: trimmed,
                    family: modelFamilyKey(for: trimmed),
                    remaining: remaining,
                    reset: reset
                )
            }

        struct BucketKey: Hashable {
            let family: String
            let remaining: Int
            let resetEpoch: Int64?
        }

        var orderedKeys: [BucketKey] = []
        var grouped: [BucketKey: [RawModelItem]] = [:]
        for item in rawItems {
            let epoch = item.reset.map { Int64($0.timeIntervalSince1970.rounded()) }
            let key = BucketKey(family: item.family, remaining: item.remaining, resetEpoch: epoch)
            if grouped[key] == nil {
                orderedKeys.append(key)
                grouped[key] = []
            }
            grouped[key]?.append(item)
        }

        return orderedKeys.compactMap { key in
            guard let items = grouped[key], let first = items.first else { return nil }
            let displayGroup = items.count == 1
                ? first.name
                : "\(first.family)（\(items.count) 个模型）"
            return AntigravityWindow(
                group: String(displayGroup.prefix(80)),
                window: "模型额度（降级）",
                remaining: first.remaining,
                reset: first.reset
            )
        }
    }

    private static func modelFamilyKey(for name: String) -> String {
        let lower = name.lowercased()
        if lower.contains("gemini") { return "Gemini" }
        if lower.contains("claude") { return "Claude" }
        if lower.contains("gpt") { return "GPT" }
        return name
    }

    static func discoverEndpoints(
        in directory: URL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".gemini/antigravity/daemon"),
        isProcessAlive: (Int32) -> Bool = { pid in pid > 0 && (kill(pid, 0) == 0 || errno == EPERM) }
    ) -> [Endpoint] {
        let files = (try? FileManager.default.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey],
            options: [.skipsHiddenFiles]
        )) ?? []
        let sortedFiles: [(url: URL, modifiedAt: Date)] = files
            .filter { $0.pathExtension == "json" }
            .compactMap { url in
                guard let attrs = try? url.resourceValues(forKeys: [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey]),
                      attrs.isRegularFile == true, (attrs.fileSize ?? .max) <= 65536 else { return nil }
                return (url, attrs.contentModificationDate ?? .distantPast)
            }
            .sorted { $0.modifiedAt > $1.modifiedAt }

        var endpoints: [Endpoint] = []
        for entry in sortedFiles {
            guard let data = try? Data(contentsOf: entry.url),
                  let endpoint = try? JSONDecoder().decode(Endpoint.self, from: data),
                  let port = endpoint.httpPort, (1...65535).contains(port),
                  let token = endpoint.csrfToken, !token.isEmpty,
                  endpoint.pid.map(isProcessAlive) ?? true else { continue }
            endpoints.append(endpoint)
            if endpoints.count >= 16 { break }
        }
        return endpoints
    }

    func fetch() async -> AntigravityStatus {
        await fetchDetailed().status
    }

    func fetchDetailed() async -> AntigravityFetchResult {
        let endpoints = Self.discoverEndpoints()
        guard !endpoints.isEmpty else {
            return AntigravityFetchResult(status: .unavailable, source: .unavailable, hasRunningDaemon: false)
        }
        let config = URLSessionConfiguration.ephemeral
        config.connectionProxyDictionary = [:]
        config.timeoutIntervalForRequest = 5
        config.timeoutIntervalForResource = 10
        let session = URLSession(configuration: config, delegate: NoRedirect(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        return await Self.fetchDetailed(endpoints: endpoints) { request in
            let (bytes, response) = try await session.bytes(for: request)
            let statusCode = (response as? HTTPURLResponse)?.statusCode ?? -1
            guard statusCode == 200, response.expectedContentLength <= 1_000_000 else {
                return (Data(), statusCode)
            }
            var body = Data()
            for try await byte in bytes {
                guard body.count < 1_000_000 else { throw CancellationError() }
                body.append(byte)
            }
            return (body, statusCode)
        }
    }

    static func fetchDetailed(endpoints: [Endpoint], transport: Transport) async -> AntigravityFetchResult {
        guard !endpoints.isEmpty else {
            return AntigravityFetchResult(status: .unavailable, source: .unavailable, hasRunningDaemon: false)
        }
        var fallbackWindows: [AntigravityWindow]?
        for endpoint in endpoints {
            guard let port = endpoint.httpPort, (1...65535).contains(port),
                  let token = endpoint.csrfToken, !token.isEmpty else { continue }

            if let summaryWindows = await query(method: "RetrieveUserQuotaSummary", port: port, token: token,
                                                payload: Data("{}".utf8), parser: Self.parse, transport: transport),
               !summaryWindows.isEmpty {
                return AntigravityFetchResult(status: .ready(summaryWindows), source: .summary, hasRunningDaemon: true)
            }

            if fallbackWindows == nil {
                let metadataPayload = Data(#"{"metadata":{"ideName":"antigravity","extensionName":"antigravity","locale":"en"}}"#.utf8)
                let withMetadata = await query(method: "GetUserStatus", port: port, token: token,
                                               payload: metadataPayload, parser: Self.parseUserStatus, transport: transport)
                let userStatusWindows: [AntigravityWindow]?
                if let withMetadata, !withMetadata.isEmpty {
                    userStatusWindows = withMetadata
                } else {
                    userStatusWindows = await query(method: "GetUserStatus", port: port, token: token,
                                                    payload: Data("{}".utf8), parser: Self.parseUserStatus, transport: transport)
                }
                if let userStatusWindows, !userStatusWindows.isEmpty {
                    fallbackWindows = userStatusWindows
                }
            }
        }

        if let fallbackWindows {
            return AntigravityFetchResult(status: .ready(fallbackWindows), source: .userStatusFallback, hasRunningDaemon: true)
        }
        return AntigravityFetchResult(status: .unavailable, source: .unavailable, hasRunningDaemon: true)
    }

    private static func query(
        method: String,
        port: Int,
        token: String,
        payload: Data,
        parser: (Data) throws -> [AntigravityWindow],
        transport: Transport
    ) async -> [AntigravityWindow]? {
        guard let url = URL(string: "http://127.0.0.1:\(port)/exa.language_server_pb.LanguageServerService/\(method)") else {
            return nil
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("1", forHTTPHeaderField: "Connect-Protocol-Version")
        request.setValue(token, forHTTPHeaderField: "x-codeium-csrf-token")
        request.httpBody = payload
        do {
            let (body, statusCode) = try await transport(request)
            guard statusCode == 200, !body.isEmpty else { return nil }
            return try parser(body)
        } catch {
            return nil
        }
    }
}

private extension String {
    var nilIfEmpty: String? { isEmpty ? nil : self }
}

struct AntigravityQuotaView: View {
    let status: AntigravityStatus
    var source: AntigravitySource = .summary
    var isStale: Bool = false

    private func label(_ window: String) -> String {
        switch window.lowercased() {
        case "5h": "5 小时"
        case "weekly": "周"
        default: window
        }
    }

    private var badgeText: String? {
        switch (source, isStale) {
        case (.userStatusFallback, true): "降级 · 可能过期"
        case (.userStatusFallback, false): "降级（仅单模型）"
        case (_, true): "可能过期"
        default: nil
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("Antigravity").fontWeight(.semibold)
                Spacer()
                if let badgeText {
                    Text(badgeText)
                        .font(.system(size: 11))
                        .foregroundStyle(isStale ? Color.orange : Color.secondary)
                }
            }
            switch status {
            case .loading: Text("正在读取本机额度…").foregroundStyle(.secondary)
            case .unavailable: Text("额度暂不可用，请确认 Antigravity 已打开并登录").foregroundStyle(.secondary)
            case let .ready(windows):
                let rows = VStack(alignment: .leading, spacing: 5) {
                    ForEach(Array(windows.enumerated()), id: \.offset) { _, item in
                        VStack(alignment: .leading, spacing: 1) {
                            HStack {
                                Text(source == .userStatusFallback ? item.group : "\(item.group) · \(label(item.window))")
                                    .lineLimit(1)
                                Spacer()
                                Text("\(item.remaining)% 剩余").monospacedDigit()
                            }
                            if let reset = item.reset {
                                Text(reset <= Date() ? "恢复时间已到，等待服务刷新" : "恢复：\(reset.formatted(date: .abbreviated, time: .shortened))")
                                    .font(.system(size: 11))
                                    .foregroundStyle(.secondary)
                            }
                        }
                    }
                }
                if windows.count > 4 {
                    ScrollView { rows.frame(maxWidth: .infinity, alignment: .leading) }.frame(maxHeight: 140)
                } else {
                    rows
                }
            }
        }
        .font(.system(size: 12))
        .accessibilityElement(children: .contain)
    }
}
