import Foundation
import Testing
@testable import CodexMeter

@Suite struct MuseQuotaTests {
    @Test func parsesFiveHourAndWeeklyWindows() throws {
        let json = #"{"require_payment":false,"is_subs_active":true,"subs_tier_name":"Muse Code Everyday Usage","subs_usage":{"window":{"used_percent":18,"window_duration_mins":300,"resets_at":1798000000},"weekly":{"used_percent":24,"resets_at":1798300000}}}"#
        let summary = try MuseQuotaService.parseSummary(Data(json.utf8))
        #expect(summary.isActive == true)
        #expect(summary.requirePayment == false)
        #expect(summary.tierName == "Muse Code Everyday Usage")
        #expect(summary.windows.count == 2)
        #expect(summary.windows[0].label == "5 小时")
        #expect(summary.windows[0].remaining == 82)
        #expect(summary.windows[0].resetsAt != nil)
        #expect(summary.windows[1].label == "周")
        #expect(summary.windows[1].remaining == 76)
        #expect(summary.windows[1].resetsAt != nil)
    }

    @Test func handlesMissingUsageOrRequirePaymentGracefully() throws {
        let json = #"{"require_payment":true,"is_subs_active":false,"subs_tier_name":"","subs_usage":null}"#
        let summary = try MuseQuotaService.parseSummary(Data(json.utf8))
        #expect(summary.requirePayment == true)
        #expect(summary.isActive == false)
        #expect(summary.tierName == nil)
        #expect(summary.windows.isEmpty)
    }

    @Test func parsesLocalUsageFileFromMuseAgent() throws {
        let json = #"{"updated_at":"2026-12-25T10:30:00+08:00","plan":"free","weekly_used_percent":70,"weekly_resets_at":"2026-12-31T10:45:00+08:00","extra_tokens_remaining":1000000000,"extra_used_percent":0}"#
        let summary = try #require(MuseQuotaService.parseLocalUsage(Data(json.utf8)))
        #expect(summary.isActive == true)
        #expect(summary.windows.count == 1)
        #expect(summary.windows[0].label == "周")
        #expect(summary.windows[0].remaining == 30)
        #expect(summary.windows[0].resetsAt != nil)
        #expect(summary.tierName?.contains("额外额度") == true)
    }

    @Test func validatesTrustedMetaVerificationURLs() {
        #expect(MuseQuotaService.isTrustedVerificationURL(URL(string: "https://auth.meta.com/device")!))
        #expect(MuseQuotaService.isTrustedVerificationURL(URL(string: "https://meta.ai/device")!))
        #expect(!MuseQuotaService.isTrustedVerificationURL(URL(string: "http://auth.meta.com/device")!))
        #expect(!MuseQuotaService.isTrustedVerificationURL(URL(string: "https://evil-meta.com/device")!))
    }

    @Test func normalizesManualTokensAndRejectsInvalidInput() {
        #expect(MuseQuotaService.normalizeToken("  Bearer dca:abc123  ") == "dca:abc123")
        #expect(MuseQuotaService.normalizeToken("dca:xyz") == "dca:xyz")
        #expect(MuseQuotaService.normalizeToken("   ") == nil)
        #expect(MuseQuotaService.normalizeToken("bad\ntoken") == nil)
    }
}
