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
        XCTAssertTrue(tabs.buttons["Book Catalog"].exists)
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
        let baseline = try XCTUnwrap(Int(String(copyCount.label.prefix(while: \.isNumber))))

        // Signing in recreates the navigation stacks to clear the former member's UI.
        tabs.buttons["Scan"].tap()
        XCTAssertTrue(code.waitForExistence(timeout: 10))
        code.tap()
        code.typeText("9780306406157\n")
        let result = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Scanner print")).firstMatch
        XCTAssertTrue(result.waitForExistence(timeout: 15))
        result.tap()
        XCTAssertTrue(app.navigationBars["Book Details"].waitForExistence(timeout: 10))
        let addOwned = app.buttons["Add owned copy"]
        for _ in 0..<6 where !addOwned.isHittable { app.swipeUp() }
        addOwned.tap()
        XCTAssertTrue(app.staticTexts["Added an owned copy."].waitForExistence(timeout: 12))
        let ungraded = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@ AND label == %@", "copy-", "Unread")).firstMatch
        for _ in 0..<4 where !ungraded.isHittable { app.swipeUp() }
        XCTAssertTrue(ungraded.isHittable)
        let copyRowID = ungraded.identifier
        ungraded.tap()
        let condition = app.buttons["copy-condition"]
        XCTAssertTrue(condition.waitForExistence(timeout: 10))
        condition.tap()
        app.buttons["Near Mint"].tap()
        let save = app.buttons["Save changes"]
        for _ in 0..<4 where !save.isHittable { app.swipeUp() }
        save.tap()
        XCTAssertTrue(app.navigationBars["Book Details"].waitForExistence(timeout: 12), "Saving should return to the same edition.")
        let graded = app.buttons[copyRowID]
        for _ in 0..<6 where !graded.isHittable { app.swipeUp() }
        XCTAssertTrue(graded.isHittable, "The edited copy should still be in this edition.")
        XCTAssertEqual(graded.label, "Unread · Near Mint")
        app.navigationBars["Book Details"].buttons.element(boundBy: 0).tap()
        XCTAssertTrue(app.navigationBars["Scan A Book"].waitForExistence(timeout: 30))
        XCTAssertTrue(result.waitForExistence(timeout: 10))
        result.tap()
        XCTAssertTrue(app.navigationBars["Book Details"].waitForExistence(timeout: 10))
        for _ in 0..<6 where !graded.isHittable { app.swipeUp() }
        XCTAssertTrue(graded.isHittable, "Reopening the edition should load the same copy from the library.")
        XCTAssertEqual(graded.label, "Unread · Near Mint")
        let add = app.buttons["Add to wishlist"]
        for _ in 0..<4 where !add.isHittable { app.swipeDown() }
        for _ in 0..<6 where !add.isHittable { app.swipeUp() }
        XCTAssertTrue(add.isHittable)
        add.tap()
        XCTAssertTrue(app.staticTexts["Added to your wishlist."].waitForExistence(timeout: 12))
        let link = app.buttons["Link Editions"]
        for _ in 0..<8 where !link.isHittable { app.swipeUp() }
        link.tap()
        XCTAssertTrue(app.navigationBars["Link Editions"].waitForExistence(timeout: 10))
        let query = app.textFields["edition-link-search"]
        XCTAssertEqual(query.value as? String, "Scanner print")
        let findEditions = app.buttons["Find editions"]
        for _ in 0..<4 where !findEditions.isHittable { app.swipeUp() }
        findEditions.tap()
        XCTAssertTrue(app.staticTexts["No matching editions available to link."].waitForExistence(timeout: 12))
        XCTAssertFalse(app.buttons["Submit link for review"].exists)
        app.navigationBars["Link Editions"].buttons.element(boundBy: 0).tap()
        let chooseCover = app.buttons["Choose Featured Cover"]
        for _ in 0..<8 where !chooseCover.isHittable { app.swipeUp() }
        chooseCover.tap()
        XCTAssertTrue(app.navigationBars["Choose Featured Cover"].waitForExistence(timeout: 10))
        let emptyCovers = app.descendants(matching: .any).matching(identifier: "featured-cover-empty").firstMatch
        XCTAssertTrue(emptyCovers.waitForExistence(timeout: 30),
                      "Expected the loaded, empty featured-cover list. Visible text: \(app.staticTexts.allElementsBoundByIndex.map(\.label))")
        XCTAssertEqual(emptyCovers.label, "These editions have no cover artwork yet.")
        XCTAssertFalse(app.buttons["Propose featured cover"].exists)
        app.navigationBars["Choose Featured Cover"].buttons.element(boundBy: 0).tap()
        tabs.buttons["More"].tap()
        if !app.navigationBars["Wishlist"].exists {
            app.buttons["Wishlist"].tap()
        }
        let nextCount = baseline + 1
        let expected = app.staticTexts["\(nextCount) \(nextCount == 1 ? "copy" : "copies")"]
        XCTAssertTrue(expected.waitForExistence(timeout: 15), "The new copy should appear on the member's wishlist.")
        tabs.buttons["Buying Guide"].tap()
        XCTAssertTrue(app.navigationBars["Buying Guide"].waitForExistence(timeout: 10))
        let ready = app.staticTexts.matching(NSPredicate(format: "label CONTAINS[c] %@", "titles to look for")).firstMatch
        XCTAssertTrue(ready.waitForExistence(timeout: 15))

        tabs.buttons["More"].tap()
        if app.navigationBars["Wishlist"].waitForExistence(timeout: 10) {
            app.navigationBars["Wishlist"].buttons.element(boundBy: 0).tap()
        }
        XCTAssertTrue(app.navigationBars["Starfleet Library"].waitForExistence(timeout: 15))
        let submitBook = app.buttons["Submit A Book"]
        for _ in 0..<5 where !submitBook.isHittable { app.swipeUp() }
        submitBook.tap()
        let isbn = app.textFields["definition-isbn"]
        XCTAssertTrue(isbn.waitForExistence(timeout: 15), "The new definition should open at the ISBN field.")
        let lookup = app.buttons["Look up ISBN"]
        XCTAssertTrue(lookup.waitForExistence(timeout: 10))
        lookup.tap()
        let issue = app.descendants(matching: .any).matching(identifier: "definition-error-isbn").firstMatch
        XCTAssertTrue(issue.waitForExistence(timeout: 15), "Expected an inline ISBN error after lookup. \(isbn.debugDescription)")
        XCTAssertEqual(issue.label, "Error. Enter an ISBN-10 or ISBN-13 to look up.")
        XCTAssertTrue(isbn.isHittable)
        XCTAssertLessThan(abs(issue.frame.midY - isbn.frame.midY), 110)
        isbn.tap()
        isbn.typeText("978")
        XCTAssertEqual(isbn.value as? String, "978")
        // A single accessibility query on the full form can take several
        // seconds on hosted simulators. Allow time to observe the updated rows.
        let cleared = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: issue)
        XCTAssertEqual(XCTWaiter.wait(for: [cleared], timeout: 20), .completed, "Editing the ISBN should clear its error.")
        isbn.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 3))
        lookup.tap()
        XCTAssertTrue(issue.waitForExistence(timeout: 10))
        let findCovers = app.buttons["Find Covers"]
        for _ in 0..<12 where !findCovers.isHittable { app.swipeUp() }
        XCTAssertTrue(findCovers.isHittable)
        findCovers.tap()
        let missingCoverInput = app.descendants(matching: .any).matching(identifier: "definition-cover-error-title").firstMatch
        XCTAssertTrue(missingCoverInput.waitForExistence(timeout: 10))
        let title = app.textFields["definition-title"]
        XCTAssertTrue(title.isHittable)
        title.tap()
        title.typeText("A Time to Heal")
        XCTAssertEqual(title.value as? String, "A Time to Heal", "Typing after cover validation must edit the book title.")
        let missingCleared = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: missingCoverInput)
        XCTAssertEqual(XCTWaiter.wait(for: [missingCleared], timeout: 20), .completed, "Entering a title must clear the inline Find Covers prompt.")
        for _ in 0..<12 where !findCovers.isHittable { app.swipeUp() }
        XCTAssertTrue(findCovers.isHittable)
        findCovers.tap()
        let chooser = app.navigationBars["Choose A Cover"]
        XCTAssertTrue(chooser.waitForExistence(timeout: 30))
        let titleCover = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@ AND label CONTAINS %@ AND label CONTAINS %@", "cover-choice-", "Title match", "First published 2004")).firstMatch
        XCTAssertTrue(titleCover.exists, "Title-only results should identify the possible edition.")
        chooser.buttons["Cancel"].tap()
        XCTAssertTrue(findCovers.waitForExistence(timeout: 10))
        XCTAssertFalse(app.buttons["definition-remove-cover"].exists)
        // The ISBN field, its inline message and the lookup button are consecutive
        // Form rows. Bring both controls on screen before inspecting the message.
        for _ in 0..<12 where !isbn.isHittable || !lookup.isHittable { app.swipeDown() }
        XCTAssertTrue(isbn.isHittable && lookup.isHittable)
        let restoredIssue = app.descendants(matching: .any).matching(identifier: "definition-error-isbn").firstMatch
        XCTAssertTrue(restoredIssue.waitForExistence(timeout: 5),
                      "Expected the independent ISBN error between \(isbn.debugDescription) and \(lookup.debugDescription).")
        XCTAssertEqual(restoredIssue.label, "Error. Enter an ISBN-10 or ISBN-13 to look up.")
        isbn.tap()
        isbn.typeText("9780743499927")
        for _ in 0..<12 where !findCovers.isHittable { app.swipeUp() }
        XCTAssertTrue(findCovers.isHittable)
        findCovers.tap()
        XCTAssertTrue(chooser.waitForExistence(timeout: 30))
        let publisherCover = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@ AND label CONTAINS %@ AND label CONTAINS %@", "cover-choice-", "Simon & Schuster", "ISBN match")).firstMatch
        for _ in 0..<3 where !publisherCover.isHittable { app.swipeUp() }
        XCTAssertTrue(publisherCover.isHittable)
        let assetID = String(publisherCover.identifier.dropFirst("cover-choice-".count))
        XCTAssertFalse(assetID.isEmpty)
        publisherCover.tap()
        let chooserClosed = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: chooser)
        XCTAssertEqual(XCTWaiter.wait(for: [chooserClosed], timeout: 10), .completed, "Choosing an eligible cover should return to the editor.")

        let preview = app.descendants(matching: .any).matching(identifier: "definition-cover-preview-" + assetID).firstMatch
        XCTAssertTrue(preview.waitForExistence(timeout: 10), "The draft should display the selected publisher artwork. \(app.debugDescription)")
        let credit = app.staticTexts["definition-cover-credit"]
        XCTAssertTrue(credit.waitForExistence(timeout: 5))
        XCTAssertEqual(credit.label, "Simon & Schuster · 600 × 900 px")
        let remove = app.buttons["definition-remove-cover"].firstMatch
        for _ in 0..<5 where !remove.isHittable { app.swipeUp() }
        XCTAssertTrue(remove.isHittable, "The selected cover should be removable from this draft.")
        let arcPicker = app.buttons["definition-story-arc"]
        for _ in 0..<10 where !arcPicker.isHittable { app.swipeDown() }
        XCTAssertTrue(arcPicker.isHittable)
        XCTAssertTrue([arcPicker.label, arcPicker.value as? String ?? ""].joined(separator: " ").contains("Choose a story arc"))
        arcPicker.tap()
        let standalone = app.buttons["No story arc"]
        XCTAssertTrue(standalone.waitForExistence(timeout: 5))
        standalone.tap()
        XCTAssertTrue([arcPicker.label, arcPicker.value as? String ?? ""].joined(separator: " ").contains("No story arc"))
    }
}
