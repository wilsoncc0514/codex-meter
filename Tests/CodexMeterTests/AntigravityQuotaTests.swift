import Foundation
import Testing
@testable import CodexMeter

struct AntigravityQuotaTests {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["ANTIGRAVITY_LIVE_TEST"] == "1"))
    func readsRunningLocalService() async {
        let status = await AntigravityQuotaService().fetch()
        guard case let .ready(windows) = status else {
            Issue.record("Local Antigravity quota unavailable")
            return
        }
        #expect(!windows.isEmpty)
    }
    @Test func parsesIndependentQuotaWindows() throws {
        let json = #"{"response":{"groups":[{"displayName":"Gemini","buckets":[{"window":"5h","remainingFraction":0.75,"resetTime":"2026-11-19T10:00:00Z"},{"window":"weekly","remainingFraction":0.4,"resetTime":null}]}]}}"#
        let windows = try AntigravityQuotaService.parse(Data(json.utf8))
        #expect(windows.count == 2)
        #expect(windows[0].remaining == 75)
        #expect(windows[1].remaining == 40)
        #expect(windows[0].reset != nil)
    }

    @Test func rejectsOutOfRangeAndIncompleteValues() throws {
        let json = #"{"response":{"groups":[{"displayName":"x","buckets":[{"window":"5h","remainingFraction":2},{"remainingFraction":0.5}]}]}}"#
        #expect(try AntigravityQuotaService.parse(Data(json.utf8)).isEmpty)
    }

    @Test func fallsBackToExplicitModelQuotaWithoutGuessingWindow() throws {
        let json = #"{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Model A","quotaInfo":{"remainingFraction":0.35,"resetTime":"2026-12-01T10:00:00Z"}},{"label":"Unknown","quotaInfo":{"resetTime":"2026-12-01T10:00:00Z"}},{"label":"Disabled","quotaInfo":{"remainingFraction":0.9,"disabled":true}}]}}}"#
        let windows = try AntigravityQuotaService.parseUserStatus(Data(json.utf8))
        #expect(windows.count == 1)
        #expect(windows[0].remaining == 35)
        #expect(windows[0].window == "模型额度（降级）")
        #expect(windows[0].reset != nil)
    }

    @Test func skipsMissingFractionWithoutDiscardingOtherWindows() throws {
        let json = #"{"response":{"groups":[{"displayName":"Gemini","buckets":[{"window":"5h"},{"window":"weekly","remainingFraction":0.5}]}]}}"#
        let windows = try AntigravityQuotaService.parse(Data(json.utf8))
        #expect(windows.count == 1)
        #expect(windows[0].remaining == 50)
    }

    @Test func parsesTopLevelSummaryGroupsWithoutResponseWrapper() throws {
        let json = #"{"groups":[{"displayName":"Gemini Models","buckets":[{"bucketId":"gemini-weekly","window":"weekly","remainingFraction":0.64,"resetTime":"2026-12-29T00:00:00Z"},{"bucketId":"gemini-5h","window":"5h","remainingFraction":0.82,"resetTime":"2026-12-22T05:00:00Z"}]}]}"#
        let windows = try AntigravityQuotaService.parse(Data(json.utf8))
        #expect(windows.count == 2)
        #expect(windows[0].group == "Gemini Models")
        #expect(windows[0].window == "5h")
        #expect(windows[0].remaining == 82)
        #expect(windows[1].window == "weekly")
        #expect(windows[1].remaining == 64)
    }

    @Test func treatsExhaustedProto3OmittedFractionWithResetTimeAsZeroAndSkipsDisabled() throws {
        let json = #"{"groups":[{"displayName":"Gemini","buckets":[{"bucketId":"gemini-5h","resetTime":"2026-12-22T05:00:00Z"},{"window":"weekly","remainingAmount":"0"},{"window":"5h","remainingFraction":0.9,"disabled":true}]},{"displayName":"Empty"}]}"#
        let windows = try AntigravityQuotaService.parse(Data(json.utf8))
        #expect(windows.count == 2)
        #expect(windows[0].window == "5h")
        #expect(windows[0].remaining == 0)
        #expect(windows[0].reset != nil)
        #expect(windows[1].window == "weekly")
        #expect(windows[1].remaining == 0)
    }

    @Test func fallsBackToModelOrAliasInUserStatus() throws {
        let json = #"{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"modelOrAlias":{"model":"gemini-3-pro"},"quotaInfo":{"remainingFraction":0.45}}]}}}"#
        let windows = try AntigravityQuotaService.parseUserStatus(Data(json.utf8))
        #expect(windows.count == 1)
        #expect(windows[0].group == "gemini-3-pro")
        #expect(windows[0].remaining == 45)
    }

    @Test func mergesSameFamilyModelsWithIdenticalQuotaInUserStatusWithoutMergingDistinctFamilies() throws {
        let json = #"{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Gemini 3 Pro (High)","quotaInfo":{"remainingFraction":0.8,"resetTime":"2026-12-24T12:00:00Z"}},{"label":"Gemini 3 Pro (Low)","quotaInfo":{"remainingFraction":0.8,"resetTime":"2026-12-24T12:00:00Z"}},{"label":"Gemini 3 Flash","quotaInfo":{"remainingFraction":1.0}},{"label":"Claude Sonnet 4.5","quotaInfo":{"remainingFraction":0.8,"resetTime":"2026-12-24T12:00:00Z"}},{"label":"Claude Opus 4.5","quotaInfo":{"remainingFraction":0.8,"resetTime":"2026-12-24T12:00:00Z"}}]}}}"#
        let windows = try AntigravityQuotaService.parseUserStatus(Data(json.utf8))
        #expect(windows.count == 3)
        #expect(windows[0].group == "Gemini（2 个模型）")
        #expect(windows[0].remaining == 80)
        #expect(windows[1].group == "Gemini 3 Flash")
        #expect(windows[1].remaining == 100)
        #expect(windows[2].group == "Claude（2 个模型）")
        #expect(windows[2].remaining == 80)
    }

    @Test func discoversNewestLiveDaemonFilesEvenPastSixteenStaleFiles() throws {
        let tempDir = FileManager.default.temporaryDirectory.appendingPathComponent("ag-daemon-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let base = Date(timeIntervalSince1970: 1_780_000_000)
        for index in 0..<20 {
            let file = tempDir.appendingPathComponent("dead-\(index).json")
            try Data(#"{"pid":1001,"httpPort":50000,"csrfToken":"dead"}"#.utf8).write(to: file)
            try FileManager.default.setAttributes([.modificationDate: base.addingTimeInterval(Double(index))], ofItemAtPath: file.path)
        }
        let olderLive = tempDir.appendingPathComponent("live-old.json")
        try Data(#"{"pid":2001,"httpPort":50001,"csrfToken":"old"}"#.utf8).write(to: olderLive)
        try FileManager.default.setAttributes([.modificationDate: base.addingTimeInterval(100)], ofItemAtPath: olderLive.path)

        let newerLive = tempDir.appendingPathComponent("live-new.json")
        try Data(#"{"pid":2002,"httpPort":50002,"csrfToken":"new"}"#.utf8).write(to: newerLive)
        try FileManager.default.setAttributes([.modificationDate: base.addingTimeInterval(200)], ofItemAtPath: newerLive.path)

        let discovered = AntigravityQuotaService.discoverEndpoints(in: tempDir) { pid in
            pid == 2001 || pid == 2002
        }
        #expect(discovered.map(\.httpPort) == [50002, 50001])
    }

    @Test func prefersSummaryEndpointOverEarlierUserStatusFallback() async {
        let endpoints = [
            AntigravityQuotaService.Endpoint(pid: 1, httpPort: 41001, csrfToken: "t1"),
            AntigravityQuotaService.Endpoint(pid: 2, httpPort: 41002, csrfToken: "t2")
        ]
        let result = await AntigravityQuotaService.fetchDetailed(endpoints: endpoints) { request in
            let url = request.url?.absoluteString ?? ""
            if url.contains(":41001") && url.hasSuffix("/RetrieveUserQuotaSummary") {
                return (Data(), 404)
            }
            if url.contains(":41001") && url.hasSuffix("/GetUserStatus") {
                let json = #"{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Model A","quotaInfo":{"remainingFraction":0.3}}]}}}"#
                return (Data(json.utf8), 200)
            }
            if url.contains(":41002") && url.hasSuffix("/RetrieveUserQuotaSummary") {
                let json = #"{"groups":[{"displayName":"Gemini","buckets":[{"window":"5h","remainingFraction":0.9}]}]}"#
                return (Data(json.utf8), 200)
            }
            return (Data(), 404)
        }
        #expect(result.source == .summary)
        #expect(result.hasRunningDaemon == true)
        #expect(result.status == .ready([AntigravityWindow(group: "Gemini", window: "5h", remaining: 90, reset: nil)]))
    }

    @Test func fallsBackToUserStatusWhenAllEndpointsLackSummary() async {
        let endpoints = [
            AntigravityQuotaService.Endpoint(pid: 1, httpPort: 41001, csrfToken: "t1")
        ]
        let result = await AntigravityQuotaService.fetchDetailed(endpoints: endpoints) { request in
            let url = request.url?.absoluteString ?? ""
            if url.hasSuffix("/GetUserStatus") {
                let json = #"{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Model A","quotaInfo":{"remainingFraction":0.75}}]}}}"#
                return (Data(json.utf8), 200)
            }
            return (Data(), 404)
        }
        #expect(result.source == .userStatusFallback)
        #expect(result.hasRunningDaemon == true)
        #expect(result.status == .ready([AntigravityWindow(group: "Model A", window: "模型额度（降级）", remaining: 75, reset: nil)]))
    }
}
