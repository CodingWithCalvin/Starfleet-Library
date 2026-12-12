import XCTest
@testable import StarfleetLibrary

final class EditionLinkTests: XCTestCase {
    func testCombinedReviewNeedsBothSelectedConfirmationsAndSendsBoth() {
        let target = edition(id: "target", work: "story", version: 3, isbn: "123", cover: "image")
        let link: JSON = .object(["targetEdition": target])
        let cover: JSON = .object(["edition": target])
        let review = ProposalWorkReview(.object(["workLink": link, "workCover": cover]))
        XCTAssertTrue(review.changesCover)
        XCTAssertFalse(review.allowsApproval(linkConfirmed: true, coverConfirmed: false))
        XCTAssertFalse(review.allowsApproval(linkConfirmed: false, coverConfirmed: true))
        XCTAssertTrue(review.allowsApproval(linkConfirmed: true, coverConfirmed: true))
        XCTAssertEqual(review.confirmationFields(linkConfirmed: true, coverConfirmed: true),
                       ["confirmsWorkLink": .bool(true), "confirmsWorkCover": .bool(true)])
        let linkOnly = ProposalWorkReview(.object(["workLink": link]))
        XCTAssertEqual(linkOnly.confirmationFields(linkConfirmed: true, coverConfirmed: false), ["confirmsWorkLink": .bool(true)])
        let stale = ProposalWorkReview(.object(["workLink": .object(["targetEdition": target, "stale": .bool(true)])]))
        XCTAssertFalse(stale.allowsApproval(linkConfirmed: true, coverConfirmed: true))
    }

    func testLinkReviewDescribesTheTwoEditionsAndWhatHappenedToCopies() throws {
        let ebook: JSON = .object(["title": .string("A Fury Scorned"), "format": .number(2), "isbn": .string("9780743421218")])
        let paperback: JSON = .object(["title": .string("A Fury Scorned"), "format": .number(0), "isbn": .string("9780671527037")])
        var proposal: [String: JSON] = [
            "state": .number(0), "metadata": ebook, "workLink": .object(["targetEdition": .object(["metadata": paperback])])
        ]
        let pending = ProposalWorkReview(.object(proposal))
        XCTAssertEqual(pending.heading, "Link These Editions")
        XCTAssertEqual(pending.editionLabels.first, "E-book")
        XCTAssertEqual(pending.editionLabels.second, "Paperback")
        let summary = try XCTUnwrap(pending.summary)
        XCTAssertEqual(summary, "Approval will link the e-book and paperback editions of “A Fury Scorned” as one book. Cover view groups linked editions under one cover. In the catalog table, expand their shared row to see each edition’s format and ISBN. Members keep their individual copies.")
        XCTAssertNil(pending.existingLinksNote)
        proposal["relatedEditions"] = .array([.object(["id": .string("another-edition")])])
        let group = try XCTUnwrap(ProposalWorkReview(.object(proposal)).existingLinksNote)
        XCTAssertTrue(group.contains("Only the e-book will join the paperback’s group"))
        XCTAssertTrue(group.contains("Other editions already linked to the e-book will stay in their current group"))

        proposal["state"] = .number(1)
        let approved = ProposalWorkReview(.object(proposal))
        XCTAssertEqual(approved.heading, "Editions Linked")
        XCTAssertNil(approved.existingLinksNote)
        XCTAssertTrue(try XCTUnwrap(approved.summary).contains("Approval linked"))
        for (state, heading) in [(2, "Edition Link Rejected"), (3, "Edition Link Superseded")] {
            proposal["state"] = .number(Double(state))
            let closed = ProposalWorkReview(.object(proposal))
            XCTAssertEqual(closed.heading, heading)
            XCTAssertTrue(try XCTUnwrap(closed.summary).contains("This proposal requested a link"))
            XCTAssertNil(closed.existingLinksNote)
        }
    }

    func testSameFormatAndUnspecifiedEditionsHaveDistinctHeadings() {
        let comic: JSON = .object(["kind": .number(1), "format": .number(0)])
        let pair = EditionLinkLabels(comic, comic)
        XCTAssertEqual(pair.first, "First paperback")
        XCTAssertEqual(pair.second, "Second paperback")
        XCTAssertTrue(pair.explanation(state: 0).contains("the two paperback editions as one comic"))
        let missing = EditionLinkLabels(.null, .null)
        XCTAssertEqual(missing.first, "First edition")
        XCTAssertEqual(missing.second, "Second edition")
    }

    func testReviewUsesExactBaseAndOnlyShowsChangedPublicFields() throws {
        let old: JSON = .object(["title": .string("Same title"), "format": .number(0), "coverAssetId": .string("old"), "pageCount": .number(0)])
        let new: JSON = .object(["title": .string("Same title"), "format": .number(1), "coverAssetId": .string("new"), "internalId": .string("private")])
        var fields: [String: JSON] = ["baseVersion": .number(1), "metadata": new, "baseMetadata": old,
                                      "current": .object(["version": .number(4), "metadata": new])]
        let compared = ProposalMetadataReview(proposal: .object(fields))
        XCTAssertEqual(compared.fields.map(\.id), ["format", "coverAssetId"])
        XCTAssertEqual(compared.fields.last?.before, .string("old"))
        XCTAssertEqual(compared.fields.last?.after, .string("new"))
        XCTAssertEqual(ProposalMetadataReview.display("format", .number(1)), "Hardcover")
        fields["baseMetadata"] = nil
        let unavailable = ProposalMetadataReview(proposal: .object(fields))
        XCTAssertTrue(unavailable.missingBaseline)
        XCTAssertTrue(unavailable.fields.isEmpty)
        fields["current"] = .object(["version": .number(1), "metadata": old])
        XCTAssertEqual(ProposalMetadataReview(proposal: .object(fields)).fields.map(\.id), ["format", "coverAssetId"])
        fields["baseVersion"] = .number(0)
        XCTAssertEqual(ProposalMetadataReview(proposal: .object(fields)).fields.map(\.id), ["title", "format", "coverAssetId"])
        XCTAssertEqual(ProposalMetadataReview.display("storyArcId", .null), "No story arc")
        let sameArc = ProposalMetadataReview(metadata: .object(["storyArcId": .string("none")]), baseVersion: 1,
                                             baseline: .object(["storyArcId": .string("")]))
        XCTAssertTrue(sameArc.fields.isEmpty)
        XCTAssertEqual(ProposalMetadataReview.display("storyArcId", .string("none")), "No story arc")
        XCTAssertEqual(ProposalMetadataReview.display("storyArcPart", .number(0)), "Omnibus")
        let arc = try XCTUnwrap(ShelfReference.fixture.arcs.first)
        XCTAssertEqual(ProposalMetadataReview.display("storyArcId", .string(arc.id), reference: .fixture), arc.name)
    }

    private func edition(id: String, work: String, version: Int, isbn: String, kind: Int = 0, cover: String = "") -> JSON {
        .object(["id": .string(id), "workId": .string(work), "version": .number(Double(version)),
                 "metadata": .object(["title": .string("A Fury Scorned"), "kind": .number(Double(kind)), "format": .number(0),
                                      "isbn": .string(isbn), "coverAssetId": .string(cover)])])
    }

    func testMatchingTitlesAndDifferentISBNsRequireChoosingAnEdition() {
        let source = edition(id: "print", work: "print-work", version: 2, isbn: "9780671527037")
        let target = edition(id: "digital", work: "digital-work", version: 4, isbn: "9780743421218")
        var selection = EditionLinkSelection(source: source)
        XCTAssertTrue(selection.accepts(target))
        XCTAssertNil(selection.submission)
        selection.target = target
        XCTAssertEqual(selection.submission, .object(["baseVersion": .number(2), "targetEditionId": .string("digital"), "targetVersion": .number(4)]))
    }

    func testIneligibleTargetsCannotBeSubmitted() {
        let source = edition(id: "one", work: "work", version: 1, isbn: "")
        let excluded = [source, edition(id: "two", work: "work", version: 1, isbn: ""),
                        edition(id: "comic", work: "new-work", version: 1, isbn: "", kind: 1),
                        edition(id: "pending", work: "new-work", version: 0, isbn: "")]
        for candidate in excluded {
            let selection = EditionLinkSelection(source: source, target: candidate)
            XCTAssertFalse(selection.accepts(candidate))
            XCTAssertNil(selection.submission)
        }
    }

    func testLinkKeepsTheCurrentCoverUntilAnEditionWithArtworkIsChosen() {
        let source = edition(id: "print", work: "source", version: 3, isbn: "9780671527037", cover: "paperback-art")
        let target = edition(id: "digital", work: "target", version: 2, isbn: "9780743421218", cover: "ebook-art")
        var selection = EditionLinkSelection(source: source, target: target)
        XCTAssertEqual(selection.coverChoices.map { $0["id"].text }, ["print", "digital"])
        XCTAssertNil(selection.submission?.fields["coverEditionId"])
        selection.coverEditionID = "print"
        XCTAssertEqual(selection.submission?["coverEditionId"], .string("print"))
        selection.coverEditionID = "digital"
        XCTAssertEqual(selection.submission?["coverEditionId"], .string("digital"))
        selection.target = edition(id: "unillustrated", work: "other", version: 1, isbn: "")
        XCTAssertNil(selection.coverEditionID)
        XCTAssertEqual(selection.coverChoices.map { $0["id"].text }, ["print"])
        selection.coverEditionID = "unillustrated"
        XCTAssertNil(selection.submission)
    }

    func testLinkedEditionLabelUsesTheFullCatalogCountEvenWhenOnlyOneEditionIsVisible() throws {
        let book = edition(id: "paper", work: "work", version: 1, isbn: "9780671527037")
        var fields = book.fields
        fields["count"] = .number(4)
        XCTAssertNil(JSON.object(fields).linkedEditionLabel)
        for count in [0, 1] {
            fields["linkedEditionCount"] = .number(Double(count))
            XCTAssertNil(JSON.object(fields).linkedEditionLabel)
        }
        fields["linkedEditionCount"] = .number(2)
        let visible = [ShelfRow(edition: .object(fields), reference: .fixture)]
        let group = try XCTUnwrap(ShelfGroup.group(visible).first)
        XCTAssertEqual(group.representative.edition.linkedEditionLabel, "2 linked editions")
    }

    func testGroupedCoverCanComeFromAnEditionOutsideTheShelf() throws {
        let owned = edition(id: "owned", work: "work", version: 1, isbn: "9780671527037", cover: "owned-art")
        var fields = owned.fields
        fields["featuredCoverAssetId"] = .string("art-from-another-edition")
        let row = ShelfRow(edition: .object(fields), reference: .fixture)
        let group = try XCTUnwrap(ShelfGroup.group([row]).first)
        XCTAssertEqual(group.coverAssetID, "art-from-another-edition")
        XCTAssertEqual(group.representative.metadata["coverAssetId"], .string("owned-art"))
        XCTAssertEqual(group.rows.count, 1)
        XCTAssertEqual(group.formatBadges, ["Paperback"])
        XCTAssertEqual(ShelfGroup.group([ShelfRow(edition: owned, reference: .fixture)]).first?.coverAssetID, "owned-art")
    }
}
