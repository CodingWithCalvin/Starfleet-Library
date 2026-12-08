import XCTest
@testable import StarfleetLibrary

final class DefinitionDraftTests: XCTestCase {
    private let paperback: JSON = .object([
        "title": .string("A Time to Die"), "format": .number(0), "publicationType": .number(0),
        "isbn": .string("9780743467662"), "publisher": .string("Pocket Books"), "series": .number(1),
        "storyArcId": .string("a-time-to"), "storyArcPart": .number(2), "coverAssetId": .string("test-cover")
    ])

    private func publisherDirectory() throws -> CatalogPublishers {
        try CatalogPublishers(.object([
            "publishers": .array(["Pioneer Books", "Pocket Books", "DK"].map(JSON.string)),
            "aliases": .object(["Dorling Kindersley": .string("DK"), "Legacy Pocket": .string("Pocket Books")]),
            "labels": .object(["DK": .string("DK (Dorling Kindersley)")])
        ]))
    }

    func testPastedAuthorCreditsStayEditableAndSaveWithCommas() {
        let pasted = "  Judith and Garfield Reeves-Stevens ;\n ; Martin Luther King, Jr.;D. C. Fontana; "
        let credit = "Judith and Garfield Reeves-Stevens, Martin Luther King, Jr., D. C. Fontana"
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        draft.edit("authors", pasted)
        XCTAssertEqual(draft["authors"], pasted)
        XCTAssertEqual(draft.submission["metadata"]["authors"].text, credit)
        draft.finishAuthorEntry()
        XCTAssertEqual(draft["authors"], credit)
        draft.applyLookup(.object(["authors": .string("Another author")]))
        XCTAssertEqual(draft["authors"], credit)
        XCTAssertEqual(CurationLabels.authorCredit(credit), credit)
        XCTAssertEqual(CurationLabels.authorCredit("Smith, Jr. and D’Angelo"), "Smith, Jr. and D’Angelo")
        XCTAssertEqual(CurationLabels.authorCredit(" ; ; "), "")
    }

    func testLookupRevisionAndValidationUseTheSameAuthorCredit() {
        let metadata: JSON = .object(["title": .string("A Fury Scorned"), "authors": .string("Pamela Sargent;George Zebrowski")])
        let edition: JSON = .object(["metadata": metadata])
        let credit = "Pamela Sargent, George Zebrowski"
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        draft.applyLookup(metadata)
        XCTAssertEqual(draft["authors"], credit)
        draft.edit("isbn", "other edition")
        XCTAssertEqual(draft["authors"], "")
        let validation = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: metadata)
        XCTAssertTrue(validation.readOnly("authors"))
        for original in [DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil),
                         DefinitionDraft(edition: nil, proposal: edition, related: nil, row: nil),
                         DefinitionDraft(edition: nil, proposal: nil, related: edition, row: nil), validation] {
            XCTAssertEqual(original["authors"], credit)
            XCTAssertEqual(original.submission["metadata"]["authors"].text, credit)
        }
    }

    func testPublisherPickerSearchesAliasesAndDisplaysOfficialLabelsInOrder() throws {
        let publishers = try publisherDirectory()
        XCTAssertEqual(publishers.names.map { publishers.displayName(for: $0) }, ["DK (Dorling Kindersley)", "Pioneer Books", "Pocket Books"])
        XCTAssertEqual(publishers.matching(" Dorling  Kindersley "), ["DK"])
        XCTAssertEqual(publishers.matching("kinders"), ["DK"])
        XCTAssertEqual(publishers.matching("pocket"), ["Pocket Books"])
        XCTAssertTrue(publishers.isApproved("dk (dorling kindersley)"))
        XCTAssertEqual(publishers.preferredName(for: "DK (Dorling Kindersley)"), "DK")
        XCTAssertEqual(publishers.preferredName(for: "LEGACY  Pocket"), "Pocket Books")
        XCTAssertFalse(publishers.isApproved("Pocket Books UK"))
        XCTAssertThrowsError(try CatalogPublishers(.null))
    }

    func testPublisherLookupsAndExistingRevisionsKeepTheCanonicalPayloadAndManualChoice() throws {
        let publishers = try publisherDirectory()
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        draft.applyLookup(.object(["publisher": .string("Dorling Kindersley")]))
        draft.publishers = publishers
        XCTAssertEqual(publishers.displayName(for: draft["publisher"]), "DK (Dorling Kindersley)")
        XCTAssertEqual(draft.submission["metadata"]["publisher"], .string("DK"))
        draft.edit("isbn", "new search")
        XCTAssertEqual(draft["publisher"], "")
        draft.edit("publisher", " New   Imprint ")
        draft.applyLookup(.object(["publisher": .string("DK")]))
        XCTAssertFalse(publishers.isApproved(draft["publisher"]))
        XCTAssertEqual(draft.submission["metadata"]["publisher"], .string("New Imprint"))

        let existing: JSON = .object(["id": .string("edition"), "version": .number(1),
                                      "metadata": .object(["publisher": .string("legacy pocket")])])
        var revision = DefinitionDraft(edition: existing, proposal: nil, related: nil, row: nil)
        revision.publishers = publishers
        XCTAssertEqual(revision.submission["metadata"]["publisher"], .string("Pocket Books"))
        revision.edit("publisher", "Dorling Kindersley")
        XCTAssertEqual(revision.submission["metadata"]["publisher"], .string("DK"))
    }

    func testCoverSearchIncludesEnteredCreditsAndOnlySharesOfficialBookPaths() {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        XCTAssertEqual(draft.coverSearchQuery, [:])
        draft.edit("title", "  A Time to Heal ")
        draft.edit("authors", "  David Mack; Jane Doe  ")
        let path = "/books/A-Time-to-Heal/David-Mack/9780743499927"
        let product = "https://www.simonandschuster.com" + path
        draft.edit("officialSourceUrl", product + "?campaign=abc#reviews")
        XCTAssertEqual(draft.coverSearchQuery, ["title": "A Time to Heal", "authors": "David Mack, Jane Doe", "page": product])
        for unrelated in ["https://example.org" + path, "https://www.simonandschuster.com/account",
                          "http://www.simonandschuster.com" + path, "https://reading@www.simonandschuster.com" + path] {
            draft.edit("officialSourceUrl", unrelated)
            XCTAssertNil(draft.coverSearchQuery["page"])
        }
    }

    func testLookupKeepsHumanEditsAndClearsOnlyOldSuggestions() {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        draft.edit("format", "2")
        draft.applyLookup(.object([
            "title": .string("First suggestion"), "suggestedFormat": .number(0),
            "publisher": .string("Pocket"), "officialSourceUrl": .string("https://example.org/source")
        ]))
        XCTAssertEqual(draft["format"], "2")
        draft.edit("publisher", "Pocket Books")
        draft.edit("isbn", "9798217305872")
        XCTAssertEqual(draft["title"], "")
        XCTAssertEqual(draft["officialSourceUrl"], "")
        XCTAssertEqual(draft["publisher"], "Pocket Books")
        draft.applyLookup(.object(["isbn": .string("9798217305872"), "title": .string("Star Trek Timelines"), "suggestedFormat": .number(1)]))
        XCTAssertEqual(draft["title"], "Star Trek Timelines")
        XCTAssertEqual(draft["format"], "2")
    }

    func testRevisionCarriesBaseAndLocksIdentifierAndFormat() {
        let edition: JSON = .object(["id": .string("edition"), "version": .number(3), "metadata": paperback])
        var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil)
        draft.edit("isbn", "other")
        draft.edit("format", "3")
        draft.edit("title", "Updated title")
        XCTAssertEqual(draft.submission["editionId"], .string("edition"))
        XCTAssertEqual(draft.submission["baseVersion"], .number(3))
        XCTAssertEqual(draft.submission["metadata"]["isbn"], paperback["isbn"])
        XCTAssertEqual(draft.submission["metadata"]["format"], paperback["format"])
        XCTAssertEqual(draft.submission["metadata"]["title"], .string("Updated title"))
    }

    func testUnknownFormatAndRelatedEditionStayUnselected() {
        let related: JSON = .object(["metadata": paperback, "workId": .string("work")])
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: related, row: nil)
        XCTAssertEqual(draft.issue?.0, "format")
        XCTAssertEqual(draft["isbn"], "")
        XCTAssertEqual(draft["coverAssetId"], "")
        XCTAssertEqual(draft.submission["workId"], .string("work"))
        draft.edit("format", "2")
        draft.edit("publisherIdentifier", "digital-edition")
        XCTAssertEqual(draft.issue?.0, "storyArcId")
        XCTAssertTrue(draft.readOnly("storyArcPart"))
        draft.edit("storyArcId", "none")
        XCTAssertNil(draft.issue)
    }

    func testEditingLegacyStandaloneKeepsTheSavedArcUntilAnExplicitChoice() {
        for saved in ["", "none"] {
            let edition: JSON = .object(["metadata": .object(["storyArcId": .string(saved)])])
            var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil)
            XCTAssertEqual(draft.selectedStoryArc, "none")
            draft.edit("authors", "Verified author")
            XCTAssertEqual(draft.submission["metadata"]["storyArcId"], .string(saved))
            draft.edit("storyArcId", "avatar")
            XCTAssertFalse(draft.readOnly("storyArcPart"))
            draft.edit("storyArcPart", "0")
            XCTAssertEqual(draft.submission["metadata"]["storyArcPart"], .number(0))
            draft.edit("storyArcId", "none")
            XCTAssertTrue(draft.readOnly("storyArcPart"))
            XCTAssertEqual(draft.submission["metadata"]["storyArcPart"], .null)
        }
    }

    func testSpreadsheetRulesAndSupersedingSubmission() {
        let row: JSON = .object(["title": .string("Comic title"), "authors": .string("Author"), "format": .number(0), "kind": .number(1)])
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: row)
        draft.edit("title", "Different title")
        XCTAssertEqual(draft["title"], "Comic title")
        XCTAssertTrue(draft.readOnly("publicationType"))
        XCTAssertEqual(draft.submission["metadata"]["kind"], .number(1))
        let proposal: JSON = .object(["id": .string("proposal"), "editionId": .string("edition"), "baseVersion": .number(3), "metadata": paperback])
        let replacement = DefinitionDraft(edition: nil, proposal: proposal, related: nil, row: nil)
        XCTAssertEqual(replacement.submission["supersedes"], proposal["id"])
        XCTAssertEqual(replacement.submission["baseVersion"], proposal["baseVersion"])
    }
}
