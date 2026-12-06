import XCTest

final class LibraryJourneyTests: XCTestCase {
    @MainActor
    func testShoppingAndAccountJourney() throws {
        continueAfterFailure = false
        let environment = ProcessInfo.processInfo.environment
        let email = try XCTUnwrap(environment["LIBRARY_FIXTURE_EMAIL"], "Start the disposable local iOS test service with its member fixture.")
        let password = try XCTUnwrap(environment["LIBRARY_FIXTURE_PASSWORD"], "The local test account must have a password.")
        let app = XCUIApplication()
        app.launchEnvironment["STARFLEET_TEST_SERVER"] = "http://localhost:5268"
        app.launchArguments += ["-AppleLanguages", "(en)", "-AppleLocale", "en_US"]
        app.launch()

        let tabs = app.tabBars.firstMatch
        XCTAssertTrue(tabs.buttons["Scan"].waitForExistence(timeout: 30))
        tabs.buttons["Scan"].tap()
        let code = app.textFields["ISBN or retail barcode"]
        XCTAssertTrue(code.waitForExistence(timeout: 10))
        code.tap()
        code.typeText("9781234567890\n")
        let invalid = app.staticTexts["Check the digits and try the ISBN or retail barcode again."]
        XCTAssertTrue(invalid.waitForExistence(timeout: 15))
        XCTAssertGreaterThanOrEqual(invalid.frame.minY, code.frame.minY)
        XCTAssertLessThan(invalid.frame.minY - code.frame.maxY, 70)

        tabs.buttons["Collection"].tap()
        XCTAssertTrue(app.buttons["Create an account"].waitForExistence(timeout: 10))
        app.buttons["Create an account"].tap()
        XCTAssertTrue(app.buttons["Send verification link"].exists)
        app.buttons["Forgot password?"].tap()
        XCTAssertTrue(app.buttons["Send reset link"].exists)
        app.buttons["Back to sign in"].tap()

        let emailField = app.textFields["Email address"]
        emailField.tap()
        emailField.typeText(email)
        let passwordField = app.secureTextFields["Password"]
        passwordField.tap()
        passwordField.typeText(password)
        app.buttons["Sign in"].tap()

        XCTAssertTrue(app.navigationBars["Collection"].waitForExistence(timeout: 20))
        let copyCount = app.staticTexts.matching(NSPredicate(format: "label MATCHES %@", #"^[0-9]+ cop(y|ies)$"#)).firstMatch
        XCTAssertTrue(copyCount.waitForExistence(timeout: 12), "The member’s collection should finish loading.")

        tabs.buttons["More"].tap()
        app.buttons["Wishlist"].tap()
        XCTAssertTrue(app.navigationBars["Wishlist"].waitForExistence(timeout: 10))
        XCTAssertTrue(copyCount.waitForExistence(timeout: 12), "The wishlist should finish loading.")
        tabs.buttons["Buying guide"].tap()
        XCTAssertTrue(app.navigationBars["Buying guide"].waitForExistence(timeout: 10))
    }
}
