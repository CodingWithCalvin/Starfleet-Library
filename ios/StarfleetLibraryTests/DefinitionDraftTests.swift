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
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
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

    func testAuthorDirectoryKeepsDistinctNamesAndMatchesInitials() throws {
        XCTAssertEqual(CatalogAuthor.nameKey("  J. M. Dillard"), CatalogAuthor.nameKey("J.M. Dillard"))
        XCTAssertNotEqual(CatalogAuthor.nameKey("A. Renée"), CatalogAuthor.nameKey("A. Renee"))
        XCTAssertNotEqual(CatalogAuthor.nameKey("Mary Ann"), CatalogAuthor.nameKey("Maryann"))
        XCTAssertThrowsError(try CatalogAuthor(.object(["id": .string("invalid"), "name": .string("Author")])))
    }

    func testSelectingDirectoryAuthorsPreservesCreditOrderAndProtectsLookups() {
        let first = CatalogAuthor(id: UUID().uuidString, name: "Pamela Sargent")
        let second = CatalogAuthor(id: UUID().uuidString, name: "George Zebrowski")
        let related: JSON = .object(["metadata": paperback])
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: related, row: nil, reference: .fixture)
        draft.edit("format", "2")
        draft.edit("isbn", "9780743421218")
        draft.edit("storyArcId", "none")
        draft.applyLookup(.object(["authors": .string("Pamela Sargent; George Zebrowski")]))
        draft.edit("publisherIdentifier", "A Fury Scorned fixture")
        XCTAssertEqual(draft.issue?.0, "authors")
        draft.selectAuthors([first, second, first])
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft["authors"], "Pamela Sargent, George Zebrowski")
        draft.edit("isbn", "9780743421218")
        draft.applyLookup(.object(["authors": .string("Another writer")]))
        XCTAssertEqual(draft.lookupSuggestions.first { $0.id == "authors" }?.suggested, "Another writer")
        XCTAssertEqual(draft.submission["metadata"]["authorIds"], .array([.string(first.id), .string(second.id)]))
        draft.selectAuthors([second, first])
        XCTAssertEqual(draft["authors"], "George Zebrowski, Pamela Sargent")
        draft.selectAuthors([])
        XCTAssertEqual(draft["authors"], "")
        XCTAssertEqual(draft.submission["metadata"]["authorIds"], .array([]))
    }

    func testPrintedCreditCanBePreservedAndReviewedWhenAuthorsAreLinked() throws {
        let person = CatalogAuthor(id: UUID().uuidString, name: "J.M. Dillard")
        var fields = paperback.fields
        fields["authors"] = .string("J. M. Dillard")
        let legacy = JSON.object(fields)
        var draft = DefinitionDraft(edition: .object(["metadata": legacy]), proposal: nil, related: nil, row: nil, reference: .fixture)
        XCTAssertNil(draft.issue)
        XCTAssertTrue(draft.submission["metadata"]["authorIds"].isNull)
        draft.selectAuthors([person])
        let linked = draft.submission["metadata"]
        XCTAssertEqual(linked["authors"], legacy["authors"])
        let review = ProposalMetadataReview(metadata: linked, baseVersion: 1, baseline: legacy)
        let field = try XCTUnwrap(review.fields.first { $0.id == "authors" })
        XCTAssertEqual(field.after.text, "Linked: J. M. Dillard")
        let matching = ShelfRow(edition: .object(["id": .string("linked"), "metadata": linked]), reference: .fixture)
        let similarlyNamed = ShelfRow(edition: .object(["id": .string("unlinked"), "metadata": legacy]), reference: .fixture)
        XCTAssertEqual(ShelfFilter(author: person).apply([similarlyNamed, matching], query: "").map(\.id), ["linked"])
    }

    func testLookupRevisionAndValidationUseTheSameAuthorCredit() {
        let metadata: JSON = .object(["title": .string("A Fury Scorned"), "authors": .string("Pamela Sargent;George Zebrowski")])
        let edition: JSON = .object(["metadata": metadata])
        let credit = "Pamela Sargent, George Zebrowski"
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.applyLookup(metadata)
        XCTAssertEqual(draft["authors"], credit)
        draft.edit("isbn", "other edition")
        XCTAssertEqual(draft["authors"], "")
        let validation = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: metadata, reference: .fixture)
        XCTAssertTrue(validation.readOnly("authors"))
        for original in [DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture),
                         DefinitionDraft(edition: nil, proposal: edition, related: nil, row: nil, reference: .fixture),
                         DefinitionDraft(edition: nil, proposal: nil, related: edition, row: nil, reference: .fixture), validation] {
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
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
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
        var revision = DefinitionDraft(edition: existing, proposal: nil, related: nil, row: nil, reference: .fixture)
        revision.publishers = publishers
        XCTAssertEqual(revision.submission["metadata"]["publisher"], .string("Pocket Books"))
        revision.edit("publisher", "Dorling Kindersley")
        XCTAssertEqual(revision.submission["metadata"]["publisher"], .string("DK"))
    }

    func testCoverSearchIncludesEnteredCreditsAndOnlySharesOfficialBookPaths() {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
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
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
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

    func testLookupSuggestsConflictingSeriesWithoutLosingTheChosenArcOrPart() throws {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.applyLookup(.object(["series": .number(2)]))
        draft.edit("storyArcId", "avatar")
        draft.edit("storyArcPart", "1")

        // Removing the first lookup would previously restore Other / Crossover.
        draft.edit("isbn", "another-edition")
        XCTAssertEqual(draft["series"], "2")
        draft.applyLookup(.object(["series": .number(3)]))
        XCTAssertEqual(draft["series"], "2")
        XCTAssertNil(draft.arcSeriesIssue)
        let suggestion = try XCTUnwrap(draft.lookupSuggestions.first { $0.id == "series" })
        XCTAssertEqual(suggestion.suggested, "Voyager")

        draft.useSuggestion(suggestion)
        XCTAssertEqual(draft["series"], "3")
        XCTAssertEqual(draft.selectedStoryArc, "avatar")
        XCTAssertEqual(draft["storyArcPart"], "1")
        XCTAssertNotNil(draft.arcSeriesIssue)
        draft.edit("storyArcId", "none")
        XCTAssertNil(draft.arcSeriesIssue)
    }

    func testLookupPreservesSavedNumberingOnCorrectionsAndReplacementSubmissions() {
        let candidate: JSON = .object(["series": .number(2), "bookNumber": .string("42")])
        for savedNumber in ["", "3"] {
            let saved: JSON = .object(["metadata": .object([
                "series": .number(1), "bookNumber": .string(savedNumber), "storyArcId": .string("day-of-honor")
            ])])
            for var draft in [DefinitionDraft(edition: saved, proposal: nil, related: nil, row: nil, reference: .fixture),
                              DefinitionDraft(edition: nil, proposal: saved, related: nil, row: nil, reference: .fixture)] {
                draft.applyLookup(candidate)
                XCTAssertEqual(draft["series"], "1")
                XCTAssertEqual(draft["bookNumber"], savedNumber)
                draft.edit("series", "3")
                draft.edit("bookNumber", "")
                draft.edit("storyArcPart", "3")
                draft.applyLookup(candidate)
                let metadata = draft.submission["metadata"]
                XCTAssertEqual(metadata["series"], .number(3))
                XCTAssertEqual(metadata["bookNumber"], .string(""))
                XCTAssertEqual(metadata["storyArcPart"], .number(3))
            }
        }

        var newEdition = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
        newEdition.applyLookup(candidate)
        XCTAssertEqual(newEdition["series"], "2")
        XCTAssertEqual(newEdition["bookNumber"], "42")
    }

    func testNewEditionAutofillsUntouchedFieldsAndOffersManualConflictsIndividually() throws {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.edit("title", "My title")
        draft.edit("bookNumber", "")
        draft.edit("format", "2")
        draft.applyLookup(.object(["title": .string("Lookup title"), "bookNumber": .string("7"),
                                  "suggestedFormat": .number(0), "publisher": .string("Pocket Books")]))
        XCTAssertEqual(draft["publisher"], "Pocket Books")
        XCTAssertEqual(draft["title"], "My title")
        XCTAssertEqual(draft["bookNumber"], "")
        XCTAssertEqual(draft["format"], "2")
        XCTAssertEqual(draft.lookupSuggestions.map(\.id), ["title", "bookNumber", "format"])
        let format = try XCTUnwrap(draft.lookupSuggestions.last)
        XCTAssertEqual(format.current, "E-book")
        XCTAssertEqual(format.suggested, "Paperback")
        draft.useSuggestion(format)
        XCTAssertEqual(draft["format"], "0")
        XCTAssertEqual(draft["title"], "My title")
        XCTAssertEqual(draft["bookNumber"], "")
        draft.edit("isbn", "different edition")
        XCTAssertNil(draft.lookupCandidate)
        XCTAssertTrue(draft.lookupSuggestions.isEmpty)
        XCTAssertEqual(draft["format"], "0")
    }

    func testRevisionLookupPreviewsDifferencesAndOnlyAppliesTheChosenField() throws {
        let saved: JSON = .object(["metadata": paperback])
        var draft = DefinitionDraft(edition: saved, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.publishers = try publisherDirectory()
        draft.edit("title", "My edited title")
        let before = draft.submission
        draft.applyLookup(.object([
            "title": .string("Publisher title"), "suggestedFormat": .number(1), "isbn": .string("other isbn"),
            "series": .number(2), "bookNumber": .string("5"), "publisher": .string("Legacy Pocket"),
            "authors": .string("First Author; Second Author"), "pageCount": .number(0)
        ]))
        XCTAssertEqual(draft.submission, before)
        XCTAssertEqual(draft.lookupSuggestions.map(\.id), ["title", "authors", "series", "bookNumber"])
        let title = try XCTUnwrap(draft.lookupSuggestions.first)
        XCTAssertEqual(title.current, "My edited title")
        XCTAssertEqual(title.suggested, "Publisher title")
        let numbers = try XCTUnwrap(draft.lookupSuggestions.last)
        XCTAssertEqual(numbers.label, "Series number")
        XCTAssertEqual(numbers.current, "Not set")
        let series = try XCTUnwrap(draft.lookupSuggestions.first { $0.id == "series" })
        XCTAssertEqual(series.current, "The Next Generation")
        XCTAssertEqual(series.suggested, "Deep Space Nine")
        draft.useSuggestion(series)
        XCTAssertEqual(draft["series"], "2")
        XCTAssertEqual(draft["title"], "My edited title")
        XCTAssertEqual(draft["bookNumber"], "")
        XCTAssertFalse(draft.lookupSuggestions.contains { $0.id == "series" })

        draft.edit("title", "Edited again while previewing")
        draft.useSuggestion(title)
        XCTAssertEqual(draft["title"], "Edited again while previewing")
        draft.useSuggestion(try XCTUnwrap(draft.lookupSuggestions.first { $0.id == "title" }))
        XCTAssertEqual(draft["title"], "Publisher title")
        let authors = try XCTUnwrap(draft.lookupSuggestions.first { $0.id == "authors" })
        XCTAssertEqual(authors.suggested, "First Author, Second Author")
        draft.lookupCandidate = nil
        draft.useSuggestion(authors)
        XCTAssertEqual(draft["authors"], "")
        XCTAssertTrue(draft.lookupSuggestions.isEmpty)
    }

    func testReviewShowsRemovedSeriesNumberAndAddedPart() throws {
        let review = ProposalMetadataReview(metadata: .object(["bookNumber": .string(""), "storyArcPart": .number(3)]),
                                            baseVersion: 1, baseline: .object(["bookNumber": .string("3")]))
        XCTAssertEqual(review.fields.map(\.label), ["Series number", "Part number"])
        let series = try XCTUnwrap(review.fields.first)
        XCTAssertEqual(series.before, .string("3"))
        XCTAssertEqual(ProposalMetadataReview.display(series.id, series.after, replacing: series.before), "Removed")
        let part = try XCTUnwrap(review.fields.last)
        XCTAssertEqual(ProposalMetadataReview.display(part.id, try XCTUnwrap(part.before)), "Not set")
        XCTAssertEqual(ProposalMetadataReview.display(part.id, part.after, replacing: part.before), "Part 3")
        XCTAssertEqual(ProposalMetadataReview.display("bookNumber", .null), "Not set")
    }

    func testRevisionCarriesBaseAndLocksIdentifierAndFormat() {
        let edition: JSON = .object(["id": .string("edition"), "version": .number(3), "metadata": paperback])
        var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture)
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
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: related, row: nil, reference: .fixture)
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

    func testChangingSeriesRequiresAnExplicitCompatibleArcAndKeepsThePartUntilChosen() {
        let edition: JSON = .object(["metadata": paperback])
        var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture)
        XCTAssertNil(draft.issue)
        XCTAssertFalse(draft.storyArcChoices.contains { $0.id == "avatar" })
        draft.edit("series", "2")
        XCTAssertTrue(draft.storyArcChoices.contains { $0.id == "avatar" })
        XCTAssertFalse(draft.storyArcChoices.contains { $0.id == "a-time-to" })
        XCTAssertEqual(draft.issue?.0, "storyArcId")
        XCTAssertEqual(draft.selectedStoryArc, "a-time-to")
        XCTAssertEqual(draft["storyArcPart"], "2")
        draft.edit("series", "1")
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft["storyArcPart"], "2")

        draft.edit("storyArcId", "day-of-honor")
        draft.edit("storyArcPart", "3")
        draft.edit("series", "3")
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft["storyArcPart"], "3")
        draft.edit("storyArcId", "none")
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft.submission["metadata"]["storyArcPart"], .null)
    }

    func testCorrectionPreservesOnlyTheApprovedLegacyPair() {
        var fields = paperback.fields
        fields["storyArcId"] = .string("avatar")
        let legacy: JSON = .object(fields)
        let approved: JSON = .object(["metadata": legacy])
        var draft = DefinitionDraft(edition: approved, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.edit("publisher", "Another publisher")
        XCTAssertEqual(draft.unavailableStoryArcName, "Avatar")
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft.submission["metadata"]["storyArcPart"], .number(2))
        draft.edit("series", "3")
        XCTAssertEqual(draft.issue?.0, "storyArcId")

        for current in [approved, .object(["metadata": paperback]), .null] {
            let proposal: JSON = .object(["metadata": legacy, "current": current])
            let replacement = DefinitionDraft(edition: nil, proposal: proposal, related: nil, row: nil, reference: .fixture)
            XCTAssertEqual(replacement.issue?.0, current == approved ? nil : "storyArcId")
        }
    }

    func testEditingLegacyStandaloneKeepsTheSavedArcUntilAnExplicitChoice() {
        for saved in ["", "none"] {
            let edition: JSON = .object(["metadata": .object(["storyArcId": .string(saved)])])
            var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture)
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
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: row, reference: .fixture)
        draft.edit("title", "Different title")
        XCTAssertEqual(draft["title"], "Comic title")
        XCTAssertTrue(draft.readOnly("publicationType"))
        XCTAssertEqual(draft.submission["metadata"]["kind"], .number(1))
        let proposal: JSON = .object(["id": .string("proposal"), "editionId": .string("edition"), "baseVersion": .number(3), "metadata": paperback])
        let replacement = DefinitionDraft(edition: nil, proposal: proposal, related: nil, row: nil, reference: .fixture)
        XCTAssertEqual(replacement.submission["supersedes"], proposal["id"])
        XCTAssertEqual(replacement.submission["baseVersion"], proposal["baseVersion"])
    }
}
