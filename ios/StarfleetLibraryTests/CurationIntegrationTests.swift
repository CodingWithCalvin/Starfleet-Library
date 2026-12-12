import XCTest
@testable import StarfleetLibrary

final class CurationIntegrationTests: XCTestCase {
    @MainActor
    func testMemberSubmitsAndRevisesDefinitionWithoutApprovingIt() async throws {
        let environment = ProcessInfo.processInfo.environment
        guard let email = environment["LIBRARY_FIXTURE_EMAIL"], !email.isEmpty,
              let password = environment["LIBRARY_FIXTURE_PASSWORD"], !password.isEmpty else {
            throw XCTSkip("Run ios/test-simulator.sh to start the disposable library fixture.")
        }

        let fixture = try XCTUnwrap(URL(string: "http://localhost:5268"))
        let session = LibrarySession(api: LibraryAPI(base: fixture, configuration: .ephemeral))
        try await session.refreshAccount()
        _ = try await session.post("/api/account/login", .object(["email": .string(email), "password": .string(password)]))
        try await session.refreshAccount()
        XCTAssertTrue(session.isSignedIn)
        XCTAssertFalse(session.isAdmin)

        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: try await session.refreshReferences())
        draft.edit("title", "Star Trek: Simulator Fixture")
        let author = try CatalogAuthor(await session.post("/api/catalog/authors", .object(["name": .string("Fixture Author")])))
        let matches = try CatalogAuthor.directory(await session.get("/api/catalog/authors", query: ["q": "Fixture Author"]))
        XCTAssertTrue(matches.contains(author))
        draft.selectAuthors([author])
        draft.edit("publisher", "Fixture Publisher")
        draft.edit("format", "1")
        draft.edit("publisherIdentifier", "QA-" + UUID().uuidString)
        draft.edit("officialSourceUrl", "https://publisher.example.test/star-trek/simulator")
        draft.edit("eligibilityNotes", "Synthetic licensing evidence for the disposable test catalog.")
        draft.edit("storyArcId", "none")
        XCTAssertNil(draft.issue)

        let created = try await session.post("/api/proposals", draft.submission)
        let id = created["id"].text
        XCTAssertNotNil(UUID(uuidString: id))
        XCTAssertEqual(created["state"], .number(0))

        let mine = try await session.get("/api/proposals", query: ["mine": "true"])
        let row = try XCTUnwrap(mine.items.first { $0["id"].text == id })
        XCTAssertEqual(row["metadata"]["title"], .string(draft["title"]))
        XCTAssertEqual(row["metadata"]["publisherIdentifier"], .string(draft["publisherIdentifier"]))
        XCTAssertEqual(row["metadata"]["authorIds"], .array([.string(author.id)]))
        XCTAssertEqual(row["metadata"]["format"], .number(1))
        XCTAssertEqual(row["metadata"]["officialSourceUrl"], .string(draft["officialSourceUrl"]))
        XCTAssertEqual(row["submitterId"], session.member["id"])
        XCTAssertEqual(row["approvals"], .number(0))

        let proposal = try await session.get("/api/proposals/" + id)
        do {
            _ = try await session.post("/api/proposals/\(id)/review", .object([
                "approve": .bool(true), "confirmsLicense": .bool(true),
                "confirmsMetadata": .bool(true), "comment": .string("")
            ]))
            XCTFail("The contributor was able to approve their own proposal.")
        } catch let error as APIError {
            XCTAssertEqual(error.status, 403)
        }
        do {
            try await session.approveProposalAsAdministrator(id)
            XCTFail("An ordinary member could publish a submission as administrator.")
        } catch let error as APIError {
            XCTAssertEqual(error.status, 403)
        }
        do {
            _ = try await session.get("/api/admin/overview")
            XCTFail("An ordinary member could open administration.")
        } catch let error as APIError {
            XCTAssertEqual(error.status, 403)
        }

        for action in ["export", "template"] {
            do {
                _ = try await session.download("/api/admin/catalog-workbook/" + action, accepting: LibraryFile.workbookMediaType)
                XCTFail("An ordinary member could download an administration workbook.")
            } catch let error as APIError {
                XCTAssertEqual(error.status, 403)
            }
        }

        var revision = DefinitionDraft(edition: nil, proposal: proposal, related: nil, row: nil, reference: try await session.refreshReferences())
        revision.edit("edition", "Corrected printing")
        let replacement = try await session.post("/api/proposals", revision.submission)
        XCTAssertNotEqual(replacement["id"], created["id"])
        XCTAssertEqual(replacement["editionId"], created["editionId"])
        let updated = try await session.get("/api/proposals/" + replacement["id"].text)
        XCTAssertEqual(updated["state"], .number(0))
        XCTAssertEqual(updated["metadata"]["edition"], .string("Corrected printing"))
        XCTAssertTrue(updated["current"].isNull)
        let original = try await session.get("/api/proposals/" + id)
        XCTAssertEqual(original["state"], .number(3))
    }

    @MainActor
    func testAdministratorDirectlyApprovesOwnBookAndRefreshesTheCatalog() async throws {
        guard let token = ProcessInfo.processInfo.environment["LIBRARY_FIXTURE_ADMIN_SESSION"], !token.isEmpty else {
            throw XCTSkip("Run ios/test-simulator.sh to use the disposable administrator fixture.")
        }
        let fixture = try XCTUnwrap(URL(string: "http://localhost:5268"))
        let config = URLSessionConfiguration.ephemeral
        let cookie = try XCTUnwrap(HTTPCookie(properties: [.name: "Starfleet.Session", .value: token, .domain: "localhost", .path: "/"]))
        try XCTUnwrap(config.httpCookieStorage).setCookie(cookie)
        let session = LibrarySession(api: LibraryAPI(base: fixture, configuration: config))
        try await session.refreshAccount()
        XCTAssertTrue(session.isAdmin)

        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: try await session.refreshReferences())
        draft.edit("title", "Star Trek: Administrator Approval Fixture")
        let author = try CatalogAuthor(await session.post("/api/catalog/authors", .object(["name": .string("Fixture Author")])))
        draft.selectAuthors([author])
        draft.edit("publisher", "Fixture Publisher")
        draft.edit("publisherIdentifier", "QA-" + UUID().uuidString)
        draft.edit("format", "1")
        draft.edit("storyArcId", "none")
        XCTAssertNil(draft.issue)
        let created = try await session.post("/api/proposals", draft.submission)
        let proposalID = created["id"].text
        XCTAssertNotNil(UUID(uuidString: proposalID))

        let generation = session.generation
        try await session.approveProposalAsAdministrator(proposalID)
        XCTAssertGreaterThan(session.generation, generation)
        let approved = try await session.get("/api/proposals/" + proposalID)
        XCTAssertEqual(approved["state"], .number(1))
        XCTAssertEqual(approved["approvalSource"], .string("administrator"))
        XCTAssertEqual(approved["current"]["metadata"]["title"], .string(draft["title"]))
        XCTAssertEqual(CatalogAuthor.orderedIDs(approved["current"]["metadata"]), [author.id])
        XCTAssertEqual(approved["reviews"], .array([]))
    }
}
