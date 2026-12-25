import Foundation
import Testing
@testable import CodexMeter

@Suite struct WorkBuddyQuotaTests {
    @Test func sumsPackages() throws {
        let value = try WorkBuddyQuotaService.balance(packages: [(12.5, 20), (4, 10)], totalCredits: nil)
        #expect(value == WorkBuddyBalance(remaining: 16.5, total: 30))
    }

    @Test func handlesBalanceWithoutPackageTotal() throws {
        #expect(try WorkBuddyQuotaService.balance(packages: nil, totalCredits: 8) == WorkBuddyBalance(remaining: 8, total: nil))
    }

    @Test func rejectsUnknownAndInvalidBalances() {
        #expect(throws: (any Error).self) { try WorkBuddyQuotaService.balance(packages: nil, totalCredits: nil) }
        #expect(throws: (any Error).self) { try WorkBuddyQuotaService.balance(packages: [(.nan, 10)], totalCredits: nil) }
        #expect(throws: (any Error).self) { try WorkBuddyQuotaService.balance(packages: [(-1, 10)], totalCredits: nil) }
    }

    @Test func parsesNumericStringsAndIgnoresOtherUnits() throws {
        let json = #"{"code":0,"data":{"Packages":[{"CapacityUnit":"credits","CycleRemainCapacity":"12.5","CycleTotalCapacity":"20"},{"CapacityUnit":"credits","CycleRemainCapacity":4,"CycleTotalCapacity":10},{"CapacityUnit":"tokens","CycleRemainCapacity":100,"CycleTotalCapacity":100}]}}"#
        #expect(try WorkBuddyQuotaService.parseSummary(Data(json.utf8)) == WorkBuddyBalance(remaining: 16.5, total: 30))
    }

    @Test func doesNotTreatInvalidOrNonCreditPackagesAsZero() {
        let invalid = #"{"code":0,"data":{"Packages":[{"CapacityUnit":"credits","CycleRemainCapacity":"oops","CycleTotalCapacity":"20"}]}}"#
        let other = #"{"code":0,"data":{"Packages":[{"CapacityUnit":"tokens","CycleRemainCapacity":"2","CycleTotalCapacity":"20"}]}}"#
        #expect(throws: (any Error).self) { try WorkBuddyQuotaService.parseSummary(Data(invalid.utf8)) }
        #expect(throws: (any Error).self) { try WorkBuddyQuotaService.parseSummary(Data(other.utf8)) }
    }

    @Test func parsesPackageCycleEndNameAndToleratesNullFrozenOrMalformedDates() throws {
        let now = ISO8601DateFormatter().date(from: "2026-12-24T00:00:00Z")!
        let json = #"{"code":0,"data":{"Packages":[{"PackageName":"Pro 月卡","CapacityUnit":"credits","CycleRemainCapacity":80,"CycleTotalCapacity":100,"CycleFrozenCapacity":null,"CycleEndTime":"2026-12-31T23:59:59Z"},{"PackageName":"赠送积分","CapacityUnit":"credits","CycleRemainCapacity":10,"CycleTotalCapacity":20,"ExpireTime":"invalid-date"}]}}"#
        let balance = try WorkBuddyQuotaService.parseSummary(Data(json.utf8), now: now)
        #expect(balance.remaining == 90)
        #expect(balance.total == 120)
        #expect(balance.packageName == "Pro 月卡")
        #expect(balance.cycleEnd != nil)
    }
}
