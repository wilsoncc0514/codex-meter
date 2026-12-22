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
}
