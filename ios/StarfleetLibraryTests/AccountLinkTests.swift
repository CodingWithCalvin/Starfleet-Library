import XCTest
@testable import StarfleetLibrary

final class AccountLinkTests: XCTestCase {
    func testAccountEmailRecognizesVerifyAndResetFragments() throws {
        for purpose in ["verify", "reset"] {
            let url = try XCTUnwrap(URL(string: "https://starfleetlibrary.app/?auth=\(purpose)#token=sample_-link"))
            let action = try XCTUnwrap(AccountEmailLink(url: url))
            XCTAssertEqual(action.purpose, purpose)
            XCTAssertEqual(action.token, "sample_-link")
        }
    }

    func testOtherOriginsAndTokensInTheQueryAreRejected() throws {
        for urlString in [
            "http://starfleetlibrary.app/?auth=verify#token=one",
            "https://starfleetlibrary.app.evil.example/?auth=verify#token=one",
            "https://starfleetlibrary.app@other.example/?auth=verify#token=one",
            "https://starfleetlibrary.app:8080/?auth=verify#token=one",
            "https://starfleetlibrary.app/?auth=verify&token=one",
            "https://starfleetlibrary.app/?auth=unknown#token=one",
            "https://starfleetlibrary.app/u/handle?auth=verify#token=one"
        ] {
            XCTAssertNil(AccountEmailLink(url: try XCTUnwrap(URL(string: urlString))), urlString)
        }
    }

    func testFriendlyURLsRequirePublicSharingAndUseNormalizedHandle() throws {
        XCTAssertNil(CollectionAddress.url(token: "", handle: "some-member"))
        XCTAssertEqual(CollectionAddress.url(token: "stableToken", handle: "Some-Member")?.absoluteString,
                       "https://starfleetlibrary.app/u/some-member")
        let url = try XCTUnwrap(CollectionAddress.url(token: "stableToken", handle: ""))
        let parts = try XCTUnwrap(URLComponents(url: url, resolvingAgainstBaseURL: false))
        XCTAssertEqual(parts.queryItems?.first(where: { $0.name == "public" })?.value, "stableToken")
    }

    func testPublicHandleValidationMatchesWebRules() {
        for value in ["ck1", "Enterprise-1701", String(repeating: "a", count: 30)] {
            XCTAssertTrue(CollectionAddress.validHandle(value), value)
        }
        for value in ["ab", "ab--c", "a_b", "a.b", "a/b", "-abc", "abc-", "abc\n", "ÄBC", String(repeating: "a", count: 31)] {
            XCTAssertFalse(CollectionAddress.validHandle(value), value)
        }
    }
}
