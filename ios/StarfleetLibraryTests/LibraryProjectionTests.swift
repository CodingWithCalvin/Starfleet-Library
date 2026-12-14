import XCTest
@testable import StarfleetLibrary

final class LibraryProjectionTests: XCTestCase {
    private func row(_ title: String, series: Int = 1, format: Int = 0, wish: Bool = false,
                     isbn: String = "", work: String = "work", count: Int = 1, arc: String? = nil, part: Int? = nil) -> ShelfRow {
        var m: [String: JSON] = ["title": .string(title), "series": .number(Double(series)),
                                 "format": .number(Double(format)), "isbn": .string(isbn)]
        m["storyArcId"] = arc.map(JSON.string)
        m["storyArcPart"] = part.map { .number(Double($0)) }
        let edition: JSON = .object(["id": .string(UUID().uuidString), "workId": .string(work),
                                     "count": .number(Double(count)), "metadata": .object(m)])
        return ShelfRow(edition: edition, copy: .object(["id": .string(UUID().uuidString), "ownership": .number(wish ? 1 : 0)]), reference: .fixture)
    }

    func testDuplicatePhysicalCopiesHaveIndependentOptionalGrades() {
        let edition = row("Test paperback").edition
        func copy(_ id: String, _ grade: JSON?) -> ShelfRow {
            var fields: [String: JSON] = ["id": .string(id), "ownership": .number(0)]
            fields["condition"] = grade
            return ShelfRow(edition: edition, copy: .object(fields), reference: .fixture)
        }
        let copies = [copy("first", .number(0)), copy("second", .number(4)), copy("third", nil)]
        XCTAssertEqual(copies.map(\.condition), [.poor, .nearMint, nil])
        XCTAssertNil(copy("cleared", .null).condition)
        XCTAssertNil(ShelfRow(edition: edition, reference: .fixture).condition)
        XCTAssertEqual(CopyCondition.allCases.map(\.label), ["Poor", "Fair", "Good", "Very Good", "Near Mint", "Mint"])
    }

    func testGradeRequiresOwnedPhysicalFormatAndKnownGrade() {
        func grade(_ format: JSON, ownership: JSON = .number(0), value: JSON = .number(5)) -> CopyCondition? {
            CopyCondition.saved(on: .object(["ownership": ownership, "condition": value]), format: format)
        }
        XCTAssertEqual(grade(.number(0)), .mint)
        XCTAssertEqual(grade(.number(1)), .mint)
        for format in [JSON.number(2), .number(3), .null] { XCTAssertNil(grade(format)) }
        for ownership in [JSON.number(1), .null] { XCTAssertNil(grade(.number(0), ownership: ownership)) }
        for value in [JSON.number(-1), .number(6), .number(2.5), .string("0")] {
            XCTAssertNil(grade(.number(0), value: value))
        }
    }

    func testBundledReferenceAndEquivalentISBNs() throws {
        XCTAssertEqual(ShelfReference.fixture.numbers.count, 208)
        XCTAssertTrue(ShelfReference.fixture.arcs.contains { $0.id == "dominion-war" })
        XCTAssertEqual(ShelfText.isbn("0-306-40615-2"), "9780306406157")
        XCTAssertNil(ShelfText.isbn("9781234567890"))
        XCTAssertNil(ShelfText.isbn("12345678900"))
    }

    func testShelfAndGuideUseCompatibleArcFiltersWhenSwitchingSeries() {
        var filter = GuideFilter()
        let reference = ShelfReference.fixture
        XCTAssertEqual(reference.arcs(for: filter.shelf.series).count, reference.arcs.count)
        filter.shelf.arc = "day-of-honor"
        for series in [1, 2, 3, -1] {
            filter.shelf.selectSeries(series, reference: reference)
            XCTAssertEqual(filter.shelf.arc, "day-of-honor")
            XCTAssertTrue(reference.arcs(for: series).contains { $0.id == filter.shelf.arc })
        }
        filter.shelf.selectSeries(15, reference: reference)
        XCTAssertEqual(filter.shelf.arc, "")
        XCTAssertFalse(reference.arcs(for: 15).contains { $0.id == "day-of-honor" })
    }

    func testSearchIgnoresPunctuationAndGroupedCoversCountEachFormat() throws {
        let books = [row("Q-Space", count: 2), row("Q Space", format: 2), row("Elsewhere", work: "other")]
        let result = ShelfFilter().apply(books, query: "Q Space")
        XCTAssertEqual(result.count, 2)
        let group = try XCTUnwrap(ShelfGroup.group(result).first)
        XCTAssertEqual(group.formatBadges, ["Paperback ×2", "E-book"])
    }

    @MainActor func testCatalogStatusAndDetailsUseApprovedMetadataUntilARevisionIsApproved() {
        let definition: JSON = .object(["id": .string("book"), "workId": .string("work"), "version": .number(1), "withdrawn": .bool(false),
                                        "approvedMetadata": .object(["title": .string("Published title")])])
        let pending: JSON = .object(["id": .string("change"), "state": .number(0), "baseVersion": .number(1),
                                     "metadata": .object(["title": .string("Revised title")])])
        let response: JSON = .object(["definition": definition, "linkedEditionCount": .number(2), "proposals": .array([pending])])
        let edition = CatalogBookScreen.managedEdition(response)
        XCTAssertEqual(edition["metadata"]["title"].text, "Published title")
        XCTAssertEqual(edition.linkedEditionLabel, "2 linked editions")
        XCTAssertEqual(CatalogStatus.allCases.filter { $0.includes(edition) }, [.all, .approved, .awaitingReview])

        var withdrawn = edition.fields
        withdrawn["withdrawn"] = .bool(true)
        XCTAssertEqual(CatalogStatus.allCases.filter { $0.includes(.object(withdrawn)) }, [.all, .withdrawn])
    }

    func testGroupedCatalogCoverOpensTheEditionAwaitingReview() throws {
        let paperback = ShelfRow(edition: .object(["id": .string("paper"), "workId": .string("work"), "version": .number(1),
                                                   "metadata": .object(["coverAssetId": .string("cover")])]), reference: .fixture)
        let ebook = ShelfRow(edition: .object(["id": .string("ebook"), "workId": .string("work"), "version": .number(1),
                                               "pendingProposalId": .string("revision")]), reference: .fixture)
        let group = try XCTUnwrap(ShelfGroup.group([paperback, ebook], separateUnavailable: true).first)
        XCTAssertEqual(group.representative.id, "paper")
        XCTAssertEqual(group.managementRepresentative.id, "ebook")
        XCTAssertEqual(group.coverAssetID, "cover")
    }

    func testCatalogTableGroupsOnlyMatchingPublishedEditionsOfAnExplicitWork() {
        func book(_ id: String, work: String, format: Int, version: Int = 1, withdrawn: Bool = false) -> ShelfRow {
            ShelfRow(edition: .object(["id": .string(id), "workId": .string(work), "version": .number(Double(version)),
                                       "withdrawn": .bool(withdrawn),
                                       "metadata": .object(["title": .string("Same title"), "format": .number(Double(format))])]), reference: .fixture)
        }
        let editions = [book("paper", work: "one", format: 0), book("ebook", work: "one", format: 2),
                        book("draft", work: "one", format: 0, version: 0), book("withdrawn", work: "one", format: 0, withdrawn: true),
                        book("unrelated", work: "two", format: 0)]
        let groups = ShelfGroup.group(editions, separateUnavailable: true)
        XCTAssertEqual(groups.map { $0.rows.map(\.id) }, [["paper", "ebook"], ["draft"], ["withdrawn"], ["unrelated"]])
        var filter = ShelfFilter()
        filter.format = 2
        let filtered = ShelfGroup.group(filter.apply(editions, query: "Same title"), separateUnavailable: true)
        XCTAssertEqual(filtered.map { $0.rows.map(\.id) }, [["ebook"]])
    }

    @MainActor func testUnpublishedEditionsAreSearchableAndIndividuallyReachableInCovers() {
        let definition: JSON = .object(["id": .string("draft"), "workId": .string("work"), "version": .number(0)])
        let proposal: JSON = .object(["id": .string("new"), "state": .number(0), "baseVersion": .number(0),
                                      "metadata": .object(["title": .string("Q-Space"), "authors": .string("Greg Cox")])])
        let edition = CatalogBookScreen.managedEdition(.object(["definition": definition, "proposals": .array([proposal])]))
        XCTAssertEqual(CatalogStatus.allCases.filter { $0.includes(edition) }, [.all, .awaitingReview, .unpublished])
        let draft = ShelfRow(edition: edition, reference: .fixture)
        XCTAssertEqual(ShelfFilter().apply([draft], query: "Q Space").count, 1)
        XCTAssertEqual(ShelfFilter().apply([draft], query: "Greg Cox").count, 1)
        XCTAssertEqual(draft.formatLabel, "Unknown")
        let existing = ShelfRow(edition: .object(["id": .string("published"), "workId": .string("work"), "version": .number(1)]), reference: .fixture)
        XCTAssertEqual(ShelfGroup.group([draft, existing], separateUnavailable: true).count, 2)
    }

    private func guideEdition(_ id: String, format: Int = 0, number: String = "", part: Int? = nil,
                              version: Int = 1, withdrawn: Bool = false) -> ShelfRow {
        var metadata: [String: JSON] = [
            "series": .number(1), "title": .string("Catalog \(id)"), "authors": .string("Test Author"),
            "format": .number(Double(format)), "bookNumber": .string(number), "coverAssetId": .string("art-\(id)"),
            "isbn": .string(format == 2 ? "9780743421218" : "9780306406157")
        ]
        if let part {
            metadata["storyArcId"] = .string("double-helix")
            metadata["storyArcPart"] = .number(Double(part))
        }
        return ShelfRow(edition: .object(["id": .string(id), "workId": .string("linked"), "version": .number(Double(version)),
                                          "withdrawn": .bool(withdrawn), "metadata": .object(metadata)]), reference: .fixture)
    }

    func testGuideUsesCatalogNumberAndLinkedWorkAcrossFormats() throws {
        let print = guideEdition("print", number: "100")
        let ebook = guideEdition("digital", format: 2)
        let digitalCopy = ShelfRow(edition: ebook.edition, copy: .object(["ownership": .number(0)]), reference: .fixture)
        let guide = GuideProjection(rows: [digitalCopy], reference: .fixture, catalog: [print, ebook])
        XCTAssertEqual(guide.suggestedLast(1), 100)
        var filter = GuideFilter()
        filter.shelf.series = 1
        filter.first = 100
        filter.last = 100
        let gap = try XCTUnwrap(guide.report(filter).items.first)
        XCTAssertEqual(gap.title, "Catalog print")
        XCTAssertEqual(gap.edition?.shoppingCover, "art-print")
        XCTAssertEqual(gap.isbnLabel, "Paperback ISBN 9780306406157")
        XCTAssertTrue(gap.matches("Test author", kind: -1))
        XCTAssertEqual(gap.held, ["E-book"])
        filter.shelf.format = 2
        XCTAssertTrue(guide.report(filter).items.isEmpty)
    }

    private func numberedEdition(_ id: String, _ title: String, _ number: String, publisher: String = "Pocket Books",
                                 isbn: String = "", authors: String = "", work: String? = nil, series: Int = 0) -> ShelfRow {
        let metadata: JSON = .object([
            "title": .string(title), "authors": .string(authors), "bookNumber": .string(number),
            "publisher": .string(publisher), "isbn": .string(isbn), "series": .number(Double(series)),
            "kind": .number(0), "publicationType": .number(10), "format": .number(0),
            "coverAssetId": publisher == "Titan Books" ? .string("titan-art") : .null
        ])
        let edition: JSON = .object(["id": .string(id), "workId": .string(work ?? id), "version": .number(1), "metadata": metadata])
        return ShelfRow(edition: edition, reference: .fixture)
    }

    func testGuideUsesPocketNumbersForAnUnlinkedUKReprintAndKeepsTheWishedISBN() throws {
        let cry = numberedEdition("cry", "The Cry of the Onlies", "46", isbn: "9780671681678", authors: "Judy Klass")
        let flag = numberedEdition("flag", "A Flag Full of Stars", "54", isbn: "9780671739188", authors: "Brad Ferguson")
        let uk = numberedEdition("uk", flag.title, "46", publisher: "Titan Books", isbn: "9781852863548", authors: flag.authors)
        let catalog = [uk, cry, flag]
        var filter = GuideFilter()
        filter.shelf.series = 0
        filter.first = 46
        filter.last = 54
        let items = GuideProjection(rows: [], reference: .fixture, catalog: catalog).report(filter).items
        XCTAssertEqual(items.filter { $0.title == flag.title }.map(\.id), ["number:0:54"])
        XCTAssertEqual(items.first { $0.id == "number:0:46" }?.edition?.id, "cry")
        XCTAssertEqual(items.first { $0.id == "number:0:54" }?.isbn, "9780671739188")
        let wish = ShelfRow(edition: uk.edition, copy: .object(["ownership": .number(1)]), reference: .fixture)
        let wished = GuideProjection(rows: [wish], reference: .fixture, catalog: catalog).report(filter).items
        XCTAssertEqual(wished.count, 9)
        let first = try XCTUnwrap(wished.first)
        XCTAssertEqual(first.id, "number:0:54")
        XCTAssertEqual(first.isbn, "9781852863548")
        XCTAssertTrue(first.reasons.contains("Missing TOS #54"))
        let owned = ShelfRow(edition: uk.edition, copy: .object(["ownership": .number(0)]), reference: .fixture)
        for options in [catalog, [ShelfRow]()] {
            let shopping = GuideProjection(rows: [owned], reference: .fixture, catalog: options).report(filter)
            XCTAssertFalse(shopping.items.contains { $0.id == "number:0:54" })
            XCTAssertTrue(shopping.items.contains { $0.id == "number:0:46" })
        }
        XCTAssertEqual(uk.seriesLabel, "TOS #46")
    }

    func testGuideIgnoresAmbiguousAndUnmatchedReprintNumbers() {
        let local = numberedEdition("uk", "Shared title", "401", publisher: "Titan Books", authors: "Same Writer")
        let wrongAuthor = numberedEdition("other", "A Flag Full of Stars", "46", publisher: "Titan Books", authors: "Other Writer")
        let catalog = [local, wrongAuthor, numberedEdition("a", local.title, "1"), numberedEdition("b", local.title, "2"),
                       numberedEdition("flag", wrongAuthor.title, "54", authors: "Brad Ferguson")]
        let copies = [local, wrongAuthor].map { ShelfRow(edition: $0.edition, copy: .object(["ownership": .number(0)]), reference: .fixture) }
        let projection = GuideProjection(rows: copies, reference: .fixture, catalog: catalog)
        XCTAssertEqual(projection.suggestedLast(0), 97)
        XCTAssertTrue(projection.report(GuideFilter()).items.isEmpty)
        var filter = GuideFilter()
        filter.shelf.series = 0
        let gaps = projection.report(filter).items
        XCTAssertEqual(gaps.count, 97)
        XCTAssertNil(gaps.first { $0.id == "number:0:46" }?.edition)
    }

    func testGuidePreferencesLoadWithSafeDefaultsAndRoundTrip() {
        XCTAssertEqual(GuidePreferences(.null), GuidePreferences())
        let old: JSON = .object(["numbering": .string("titan"), "preferredPublisherOnly": .bool(true)])
        XCTAssertEqual(GuidePreferences(old).payload["completeSeries"], .array([]))
        let uk = GuidePreferences(numbering: .titan, preferredPublisherOnly: true, completeSeries: [92, 0])
        XCTAssertEqual(uk.payload, .object(["numbering": .string("titan"), "preferredPublisherOnly": .bool(true),
                                            "completeSeries": .array([.number(0), .number(92)])]))
        XCTAssertEqual(GuidePreferences(uk.payload), uk)
        let values: JSON = .array([.number(1), .number(1), .number(-1), .number(1.5), .string("invalid")])
        XCTAssertEqual(GuidePreferences(.object(["completeSeries": values])).completeSeries, [1])
    }

    private func completionEdition(_ id: String, _ title: String, work: String? = nil, format: Int = 0,
                                   metadata: [String: JSON] = [:], version: Int = 1, withdrawn: Bool = false) -> ShelfRow {
        var fields: [String: JSON] = [
            "title": .string(title), "authors": .string("Test Author"), "series": .number(1),
            "format": .number(Double(format)), "kind": .number(0), "publicationType": .number(10)
        ]
        fields.merge(metadata) { _, value in value }
        let edition: JSON = .object(["id": .string(id), "workId": work.map(JSON.string) ?? .null,
                                     "version": .number(Double(version)), "withdrawn": .bool(withdrawn), "metadata": .object(fields)])
        return ShelfRow(edition: edition, reference: .fixture)
    }

    private func shelfCopy(_ edition: ShelfRow, wish: Bool = false) -> ShelfRow {
        let copy: JSON = .object(["id": .string("copy-" + edition.id), "ownership": .number(wish ? 1 : 0)])
        return ShelfRow(edition: edition.edition, copy: copy, reference: .fixture)
    }

    func testCompleteSeriesAddsApprovedTitlesAndUnstartedArcsWhileKeepingWishes() throws {
        let book = completionEdition("rain", "A Hard Rain", metadata: ["isRelaunch": .bool(true)])
        let part = completionEdition("avatar", "Avatar, Book One", metadata: [
            "series": .number(2), "storyArcId": .string("avatar"), "storyArcPart": .number(1)])
        let wish = completionEdition("wish", "Voyager wish", metadata: ["series": .number(3)])
        let catalog = [part, book, wish, completionEdition("other", "Out of scope", metadata: ["series": .number(3)]),
                       completionEdition("draft", "Unpublished", version: 0), completionEdition("old", "Withdrawn", withdrawn: true)]
        let projection = GuideProjection(rows: [shelfCopy(wish, wish: true)], reference: .fixture, catalog: catalog)
        var filter = GuideFilter()
        let goals = GuidePreferences(completeSeries: [1, 2])
        XCTAssertEqual(projection.report(filter).items.map(\.title), ["Voyager wish"])
        let report = projection.report(filter, preferences: goals)
        XCTAssertEqual(report.items.map(\.title), ["Voyager wish", "A Hard Rain", "Avatar, Book One"])
        XCTAssertEqual(report.items[1].why, ["Complete Series. You’re collecting every title in The Next Generation."])
        XCTAssertTrue(report.items[2].wishes.isEmpty)
        filter.shelf.publication = .relaunch
        XCTAssertEqual(projection.report(filter, preferences: goals).items.map(\.title), [book.title])
        filter.shelf.publication = .all
        filter.shelf.arc = "avatar"
        let arc = projection.report(filter, preferences: goals)
        XCTAssertEqual(arc.items.count, 2)
        XCTAssertEqual(arc.items.filter { $0.edition?.id == part.id }.count, 1)
        XCTAssertTrue(arc.items.allSatisfy { !$0.reasons.contains("Complete Series") })
        let offline = GuideProjection(rows: [shelfCopy(wish, wish: true)], reference: .fixture)
        XCTAssertEqual(offline.report(GuideFilter(), preferences: goals).items.map(\.title), [wish.title])
    }

    func testCompleteSeriesHonorsExplicitFormatsAndBroadGuideKeepsPrintGaps() {
        let paper = completionEdition("paper", "A Hard Rain", work: "rain")
        let hard = completionEdition("hard", "Alternate title", work: "rain", format: 1, metadata: ["isbn": .string("9780306406157")])
        let digital = completionEdition("digital", "A Hard Rain", work: "rain", format: 2)
        let ebookOnly = completionEdition("exclusive", "Digital only", format: 2, metadata: ["authors": .string("")])
        var filter = GuideFilter()
        func items(_ copies: [ShelfRow]) -> [GuideItem] {
            let projection = GuideProjection(rows: copies, reference: .fixture, catalog: [paper, hard, digital, ebookOnly])
            return projection.report(filter, preferences: GuidePreferences(completeSeries: [1])).items
        }
        XCTAssertTrue(items([shelfCopy(hard)]).isEmpty)
        XCTAssertEqual(items([shelfCopy(digital)]).first?.held, ["E-book"])
        let wishes = items([shelfCopy(digital), shelfCopy(hard, wish: true)])
        XCTAssertEqual(wishes.map(\.isbn), ["9780306406157"])
        XCTAssertEqual(wishes.first?.why, ["On your wishlist (Hardcover)"])
        filter.printOnly = false
        XCTAssertEqual(items([shelfCopy(digital)]).map(\.title), [paper.title, ebookOnly.title])
        filter.shelf.format = 2
        XCTAssertEqual(items([shelfCopy(digital)]).map(\.title), [ebookOnly.title])
        XCTAssertTrue(items([shelfCopy(digital), shelfCopy(ebookOnly)]).isEmpty)
        filter.shelf.format = 0
        XCTAssertEqual(items([shelfCopy(hard)]).map(\.title), [paper.title])
    }

    func testCompleteSeriesCoalescesLinkedAndUnlinkedPrintingsButKeepsAdaptationsDistinct() {
        let paper = completionEdition("paper", "The Q Continuum", work: "a", metadata: ["publicationType": .number(8)])
        let hard = completionEdition("hard", "Alternate title", work: "a", format: 1, metadata: ["publicationType": .number(8)])
        let reprint = completionEdition("reprint", "Star Trek: The Q Continuum", work: "b", metadata: ["publicationType": .number(8)])
        let other = completionEdition("other", paper.title, metadata: ["publicationType": .number(8), "authors": .string("Other Author")])
        let novel = completionEdition("novel", paper.title)
        let adult = completionEdition("adult", "Nemesis", metadata: ["publicationType": .number(7)])
        let youth = completionEdition("ya", "Nemesis", metadata: ["publicationType": .number(7), "isYoungAdult": .bool(true)])
        let comic = completionEdition("comic", "Nemesis", metadata: ["kind": .number(1), "publicationType": .number(1)])
        let goals = GuidePreferences(completeSeries: [1])
        for printings in [[hard, reprint, paper], [paper, hard, reprint], [reprint, paper, hard]] {
            let catalog = printings + [other, novel, adult, youth, comic]
            var filter = GuideFilter()
            let all = GuideProjection(rows: [], reference: .fixture, catalog: catalog)
            XCTAssertEqual(all.report(filter, preferences: goals).items.count, 6)
            let owned = GuideProjection(rows: [shelfCopy(reprint), shelfCopy(adult)], reference: .fixture, catalog: catalog)
            let ids = owned.report(filter, preferences: goals).items.compactMap { $0.edition?.id }.sorted()
            XCTAssertEqual(ids, ["comic", "novel", "other", "ya"])
            let wish = GuideProjection(rows: [shelfCopy(paper), shelfCopy(reprint, wish: true)], reference: .fixture, catalog: printings)
            let wished = wish.report(filter, preferences: goals).items
            XCTAssertEqual(wished.map { $0.edition?.edition["id"].text }, ["reprint"])
            XCTAssertEqual(wished.first?.why, ["On your wishlist (Paperback)"])
            filter.shelf.publication = .youngAdult
            XCTAssertEqual(owned.report(filter, preferences: goals).items.first?.edition?.id, "ya")
            filter.shelf.publication = .all
            filter.shelf.kind = 1
            XCTAssertEqual(owned.report(filter, preferences: goals).items.map(\.kind), [1])
        }
    }

    func testCompleteSeriesRespectsPublisherRulesAndSelectedNumberRanges() {
        let late = numberedEdition("late", "The Forgotten War", "57", series: 1)
        let first = numberedEdition("first", "Ghost Ship", "1", series: 1)
        let hard = completionEdition("standalone", "The Valiant", format: 1)
        let projection = GuideProjection(rows: [], reference: .fixture, catalog: [first, late, hard])
        var f = GuideFilter()
        var goal = GuidePreferences(numbering: .titan, preferredPublisherOnly: true, completeSeries: [1])
        XCTAssertEqual(projection.report(f, preferences: goal).items.map(\.title), [hard.title])
        goal.preferredPublisherOnly = false
        XCTAssertEqual(projection.report(f, preferences: goal).items.map(\.title), [first.title, hard.title])
        goal.numbering = .pocket
        f.shelf.series = 1
        f.first = 1
        f.last = 1
        let results = projection.report(f, preferences: goal).items
        XCTAssertEqual(results.map(\.title), [first.title, hard.title])
        XCTAssertEqual(results.first?.reasons, ["Missing TNG #1"])
        f.shelf.publication = .numberedNovels
        XCTAssertEqual(projection.report(f, preferences: goal).items.map(\.title), [first.title])
    }

    func testGuideGroupsCrossoverPartsAndWishesOnceAfterFiltering() throws {
        let wish = row("Zulu edition", series: 2, wish: true, arc: "day-of-honor", part: 2)
        var filter = GuideFilter()
        filter.shelf.arc = "day-of-honor"
        let projection = GuideProjection(rows: [wish], reference: .fixture)
        let report = projection.report(filter)
        let groups = GuideSection.grouped(report.items)
        XCTAssertEqual(groups.map(\.series.name), ["Deep Space Nine", "The Next Generation", "The Original Series", "Voyager"])
        XCTAssertEqual(groups.map { $0.items.count }, [2, 1, 1, 2])
        XCTAssertEqual(Set(groups.flatMap(\.items).map(\.id)).count, 6)
        let first = try XCTUnwrap(groups.first)
        XCTAssertEqual(first.items.map(\.title), ["Zulu edition", "Day of Honor: Honor Bound"])
        XCTAssertEqual(first.items.first?.why.count, 2)
        XCTAssertTrue(first.sharedText.hasPrefix("Deep Space Nine · 2 titles\n☐ Zulu edition"))
        let searched = GuideSection.grouped(report.items.filter { $0.matches("Honor Bound", kind: -1) })
        XCTAssertEqual(searched.map(\.heading), ["Deep Space Nine · 1 title"])
        XCTAssertTrue(GuideSection.grouped(report.items.filter { $0.matches("Voyager", kind: 1) }).isEmpty)
        filter.shelf.series = 3
        XCTAssertEqual(GuideSection.grouped(projection.report(filter).items).map(\.heading), ["Voyager · 2 titles"])
    }

    func testTitanReferenceUsesOnlyVerifiedRunsAndPreservesCustomRanges() throws {
        let reference = ShelfReference.fixture
        let uk = GuidePreferences(numbering: .titan, preferredPublisherOnly: true)
        let custom = numberedEdition("custom", "Custom series", "17", series: 20)
        let guide = GuideProjection(rows: [], reference: reference, catalog: [custom])
        XCTAssertEqual(reference.titanByWork.count, 90)
        XCTAssertEqual(guide.suggestedLast(20, preferences: uk), 17)
        var f = GuideFilter()
        for (series, last) in [(0, 62), (1, 28), (2, 0), (3, 0)] {
            f.shelf.series = series
            XCTAssertEqual(guide.suggestedLast(series, preferences: uk), last)
            let report = guide.report(f, preferences: uk)
            XCTAssertEqual(report.items.count, last)
            if last == 0 { XCTAssertTrue(report.warnings.contains { $0.contains("Titan Books") }) }
            for item in report.items {
                let ukBook = try XCTUnwrap(reference.titanByWork[item.id])
                XCTAssertEqual(item.isbn, ukBook.isbn)
                XCTAssertEqual(reference.numberedISBN[ukBook.isbn]?.id, item.id)
                XCTAssertTrue(item.referenceISBN)
            }
        }
        f.shelf.series = 2
        f.shelf.arc = "avatar"
        XCTAssertEqual(guide.report(f, preferences: uk).items.count, 2)
    }

    func testTitanRangePrefersUKReferenceAndMatchesUSAndUKCopies() throws {
        let us = numberedEdition("us", "A Flag Full of Stars", "54", isbn: "9780671739188")
        let uk = numberedEdition("uk", "A Flag Full of Stars", "", publisher: "Titan Books", isbn: "9781852863548")
        let catalog = [us, uk]
        let preferences = GuidePreferences(numbering: .titan)
        var f = GuideFilter()
        f.shelf.series = 0
        f.first = 28
        f.last = 46
        let guide = GuideProjection(rows: [], reference: .fixture, catalog: catalog)
        let report = guide.report(f, preferences: preferences)
        let flag = try XCTUnwrap(report.items.first { $0.title == us.title })
        XCTAssertEqual(flag.series.name, "The Original Series")
        XCTAssertEqual(GuideSection.grouped(report.items).count, 1)
        XCTAssertEqual(flag.isbn, "9781852863548")
        XCTAssertEqual(flag.reasons, ["Missing TOS #46"])
        XCTAssertTrue(flag.lines.contains("Titan Books #46 · Pocket Books #54"))
        XCTAssertTrue(flag.matches("Pocket Books #54", kind: -1))
        XCTAssertEqual(report.items.first { $0.reasons.contains("Missing TOS #28") }?.isbn, "9781852862107")
        XCTAssertEqual(us.seriesLabel, "TOS #54")
        XCTAssertEqual(uk.seriesLabel, "TOS")
        f.first = 46
        for row in catalog {
            let copy = ShelfRow(edition: row.edition, copy: .object(["ownership": .number(0)]), reference: .fixture)
            let owned = GuideProjection(rows: [copy], reference: .fixture, catalog: catalog)
            XCTAssertTrue(owned.report(f, preferences: preferences).items.isEmpty)
        }
    }

    func testStrictNumberingOnlyCreditsPreferredEditionsAndPreservesExactWishes() throws {
        let us = numberedEdition("us", "A Flag Full of Stars", "54", isbn: "9780671739188")
        let uk = numberedEdition("uk", us.title, "46", publisher: "Titan Books", isbn: "9781852863548")
        let catalog = [us, uk]
        let titan = GuidePreferences(numbering: .titan, preferredPublisherOnly: true)
        let pocket = GuidePreferences(numbering: .pocket, preferredPublisherOnly: true)
        func copy(_ edition: ShelfRow, wish: Bool = false) -> ShelfRow {
            ShelfRow(edition: edition.edition, copy: .object(["ownership": .number(wish ? 1 : 0)]), reference: .fixture)
        }
        let ownsUS = GuideProjection(rows: [copy(us)], reference: .fixture, catalog: catalog)
        let ownsUK = GuideProjection(rows: [copy(uk)], reference: .fixture, catalog: catalog)
        let f = GuideFilter()
        let key = "number:0:54"
        XCTAssertEqual(ownsUS.report(f, preferences: titan).items.first { $0.id == key }?.edition?.id, "uk")
        XCTAssertEqual(ownsUK.report(f, preferences: pocket).items.first { $0.id == key }?.edition?.id, "us")
        XCTAssertFalse(ownsUK.report(f, preferences: titan).items.contains { $0.id == key })
        let fallback = GuideProjection(rows: [copy(us)], reference: .fixture, catalog: [us])
        let missing = try XCTUnwrap(fallback.report(f, preferences: titan).items.first { $0.id == key })
        XCTAssertNil(missing.edition)
        XCTAssertEqual(missing.isbn, "9781852863548")
        XCTAssertTrue(missing.why.contains { $0.contains("Only Titan Books") })

        let wantsUK = GuideProjection(rows: [copy(us), copy(uk, wish: true)], reference: .fixture, catalog: catalog)
        XCTAssertEqual(wantsUK.report(f).items.first?.isbn, "9781852863548")
        var single = f
        single.shelf.series = 0
        single.first = 54
        single.last = 54
        let wished = GuideProjection(rows: [copy(uk, wish: true)], reference: .fixture, catalog: catalog)
        let results = wished.report(single, preferences: pocket).items
        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results.first?.isbn, "9781852863548")
        XCTAssertEqual(results.first?.preferredISBN, "Pocket Books ISBN 9780671739188")
    }

    func testGuideUsesISBNThenLinkedWorkBeforeReprintTitle() {
        let cry = numberedEdition("cry", "The Cry of the Onlies", "46", isbn: "0671681672")
        let reprint = numberedEdition("uk", "A Flag Full of Stars", "12", publisher: "Titan Books", work: cry.work)
        let exact = numberedEdition("exact", cry.title, "46", publisher: "Titan Books", isbn: "0-671-73918-2", work: cry.work)
        var filter = GuideFilter()
        filter.shelf.series = 0
        let projection = GuideProjection(rows: [], reference: .fixture, catalog: [cry, exact, reprint])
        XCTAssertEqual(projection.report(filter).items.first { $0.id == "number:0:54" }?.edition?.id, "exact")
        let linkedCopy = ShelfRow(edition: reprint.edition, copy: .object(["ownership": .number(0)]), reference: .fixture)
        let gaps = GuideProjection(rows: [linkedCopy], reference: .fixture, catalog: [cry, reprint]).report(filter).items
        XCTAssertFalse(gaps.contains { $0.id == "number:0:46" })
        XCTAssertTrue(gaps.contains { $0.id == "number:0:54" })
        let other = numberedEdition("custom", "Custom series", "17", publisher: "Titan Books", series: 20)
        XCTAssertEqual(GuideProjection(rows: [], reference: .fixture, catalog: [other]).suggestedLast(20), 17)
    }

    func testGuideArcUsesApprovedMatchingFormatAndSkipsOmnibuses() throws {
        let digital = guideEdition("digital", format: 2, part: 1)
        let catalog = [digital, guideEdition("draft", part: 1, version: 0),
                       guideEdition("old", part: 1, withdrawn: true), guideEdition("set", part: 0)]
        let guide = GuideProjection(rows: [], reference: .fixture, catalog: catalog)
        var filter = GuideFilter()
        filter.shelf.arc = "double-helix"
        let printGap = try XCTUnwrap(guide.report(filter).items.first { $0.title == "Catalog digital" })
        XCTAssertNil(printGap.edition)
        XCTAssertTrue(printGap.isbn.isEmpty)
        filter.printOnly = false
        let broadGap = try XCTUnwrap(guide.report(filter).items.first { $0.id == printGap.id })
        XCTAssertEqual(broadGap.formats, ["Print"])
        XCTAssertNil(broadGap.edition)
        XCTAssertTrue(broadGap.isbn.isEmpty)
        filter.shelf.format = 2
        let ebookGap = try XCTUnwrap(guide.report(filter).items.first { $0.title == "Catalog digital" })
        XCTAssertEqual(ebookGap.edition?.id, "digital")
        XCTAssertEqual(ebookGap.isbn, "9780743421218")
    }

    func testGuideUsesWishedEditionEvenWhenANumberedAlternativeHasArtwork() throws {
        let wish = row("My chosen edition", wish: true, isbn: "0671687085")
        var filter = GuideFilter()
        filter.shelf.series = 1
        filter.first = 9
        filter.last = 9
        let guide = GuideProjection(rows: [wish], reference: .fixture, catalog: [guideEdition("alternative", number: "9")])
        let item = try XCTUnwrap(guide.report(filter).items.first)
        XCTAssertEqual(item.edition?.edition["id"], wish.edition["id"])
        XCTAssertEqual(item.isbn, "9780671687083")
        XCTAssertFalse(item.referenceISBN)
        XCTAssertEqual(guide.report(filter).items.count, 1)
    }

    func testDoubleHelixCombinesMissingPartNumberAndWishlist() throws {
        let arc = try XCTUnwrap(ShelfReference.fixture.arcs.first { $0.id == "double-helix" })
        let shelf = arc.parts.map { p in row(p.title, wish: p.number == 6, isbn: p.isbns[0], arc: arc.id, part: p.number) }
        var filter = GuideFilter()
        filter.shelf.series = 1; filter.first = 51; filter.last = 56
        let report = GuideProjection(rows: shelf, reference: .fixture).report(filter)
        XCTAssertEqual(report.items.count, 1)
        let item = try XCTUnwrap(report.items.first)
        XCTAssertEqual(item.title, "The First Virtue")
        XCTAssertEqual(item.series.name, "The Next Generation")
        XCTAssertEqual(item.why, ["On your wishlist (Paperback)", "Missing TNG #56. You own other numbered TNG books.",
                                  "Missing Double Helix · part 6 of 6. You started this arc."])
        XCTAssertEqual(item.formats, ["Paperback"])
        XCTAssertFalse(item.referenceISBN)
    }

    func testAvatarGuideUsesAssignedParts() {
        let first = row("Avatar, Book One", series: 2, arc: "avatar", part: 1)
        let second = row("Avatar", series: 2, isbn: "0743400518", arc: "avatar", part: 2)
        XCTAssertEqual(first.membership.parts, [PartID(arc: "avatar", number: 1)])
        XCTAssertEqual(second.membership.parts, [PartID(arc: "avatar", number: 2)])

        var filter = GuideFilter()
        filter.shelf.series = 2
        filter.shelf.arc = "avatar"
        let missing = GuideProjection(rows: [first], reference: .fixture).report(filter).items
        XCTAssertEqual(missing.map(\.title), ["Avatar, Book Two"])
        XCTAssertTrue(GuideProjection(rows: [first, second], reference: .fixture).report(filter).items.isEmpty)
    }

    func testStandaloneLeftHandOfDestinyDoesNotStartEitherArc() {
        let standalone = row("The Left Hand of Destiny, Book One", series: 2, arc: "none")
        let inferredPreviously = row("Gods of Night", series: 1, isbn: "9781416551713")
        for book in [standalone, inferredPreviously] {
            XCTAssertTrue(book.membership.arcs.isEmpty)
            XCTAssertTrue(book.arcLabel.isEmpty)
            XCTAssertTrue(GuideProjection(rows: [book], reference: .fixture).report(GuideFilter()).items.isEmpty)
        }
        let trilogy = row("Gods of Night", series: 1, arc: "destiny", part: 1)
        XCTAssertEqual(trilogy.membership.parts, [PartID(arc: "destiny", number: 1)])
        var filter = ShelfFilter()
        filter.arc = "destiny"
        XCTAssertEqual(filter.apply([standalone, inferredPreviously, trilogy], query: "").map(\.id), [trilogy.id])
        XCTAssertEqual(Set(GuideProjection(rows: [standalone, trilogy], reference: .fixture).report(GuideFilter()).items.map(\.title)),
                       ["Mere Mortals", "Lost Souls"])
    }

    func testReadingOrderRequiresAnExplicitPartEvenWhenISBNOrTitleMatches() {
        let unnumbered = row("Avatar, Book Two", series: 2, isbn: "0743400518", arc: "avatar")
        XCTAssertEqual(unnumbered.membership.arcs, ["avatar"])
        XCTAssertEqual(unnumbered.arcLabel, "Avatar")
        XCTAssertTrue(unnumbered.membership.parts.isEmpty)
        let report = GuideProjection(rows: [unnumbered], reference: .fixture).report(GuideFilter())
        XCTAssertEqual(Set(report.items.map(\.title)), ["Avatar, Book One", "Avatar, Book Two"])

        let assigned = row("Avatar, Book Two", series: 2, isbn: "0743400518", arc: "avatar", part: 1)
        XCTAssertEqual(assigned.membership.parts, [PartID(arc: "avatar", number: 1)])
    }

    func testUnlistedArcKeepsItsRecordedPart() {
        let book = row("Legacy title", arc: "historical-arc", part: 4)
        XCTAssertEqual(book.arcLabel, "Unlisted story arc · Part 4")
        let saved: JSON = .object(["metadata": book.metadata])
        var draft = DefinitionDraft(edition: saved, proposal: nil, related: nil, row: nil, reference: .fixture)
        draft.edit("authors", "Updated author")
        XCTAssertEqual(draft.selectedStoryArc, "historical-arc")
        XCTAssertEqual(draft.submission["metadata"]["storyArcId"], .string("historical-arc"))
        XCTAssertEqual(draft.submission["metadata"]["storyArcPart"], .number(4))
    }

    func testOwnedNumberedBookDoesNotFillAnUnassignedArcSlot() throws {
        let arc = try XCTUnwrap(ShelfReference.fixture.arcs.first { $0.id == "double-helix" })
        let book = try XCTUnwrap(arc.parts.first)
        var filter = GuideFilter()
        filter.shelf.series = 1; filter.shelf.arc = arc.id; filter.first = 51; filter.last = 56
        let unassigned = row(book.title, isbn: try XCTUnwrap(book.isbns.first))
        let report = GuideProjection(rows: [unassigned], reference: .fixture).report(filter)
        let gap = try XCTUnwrap(report.items.first { $0.title == book.title })
        XCTAssertEqual(gap.reasons.count, 1)
        XCTAssertTrue(gap.reasons[0].hasPrefix("Missing Double Helix"))
        XCTAssertTrue(gap.held.isEmpty)
        XCTAssertTrue(report.items.contains { $0.reasons.contains("Missing TNG #52") })
    }

    func testOwningACrossoverPartStartsTheArcForOtherSeriesInTheSameFormat() {
        let projection = GuideProjection(rows: [row("Behind Enemy Lines", isbn: "067102499X", arc: "dominion-war", part: 1)], reference: .fixture)
        var filter = GuideFilter()
        filter.shelf.series = 2
        filter.shelf.format = 0
        func dominionGaps() -> Set<String> {
            Set(projection.report(filter).items.filter { item in
                item.reasons.contains { $0.hasPrefix("Missing The Dominion War · ") }
            }.map(\.title))
        }
        XCTAssertEqual(dominionGaps(), ["Call to Arms", "Sacrifice of Angels"])
        filter.shelf.format = 2
        XCTAssertTrue(dominionGaps().isEmpty)
        filter.shelf.format = 0
        filter.shelf.series = 1
        XCTAssertEqual(dominionGaps(), ["Tunnel Through the Stars"])
    }

    func testOnlyAnExplicitZeroMarksAnArcOmnibus() throws {
        let arc = try XCTUnwrap(ShelfReference.fixture.arcs.first { $0.id == "day-of-honor" })
        let title = "Day of Honor Omnibus"
        let isbn = try XCTUnwrap(arc.omnibusIsbns.first)
        let unassigned = row(title, isbn: isbn)
        XCTAssertTrue(unassigned.membership.arcs.isEmpty)
        let unknownPart = row(title, isbn: isbn, arc: arc.id)
        XCTAssertTrue(unknownPart.membership.omnibus.isEmpty)
        XCTAssertTrue(unknownPart.membership.parts.isEmpty)
        let omnibus = row(title, isbn: isbn, arc: arc.id, part: 0)
        XCTAssertEqual(omnibus.membership.omnibus, [arc.id])
        XCTAssertEqual(omnibus.membership.parts, Set(arc.parts.map { PartID(arc: arc.id, number: $0.number) }))
        let individual = row(title, isbn: isbn, arc: arc.id, part: 4)
        XCTAssertTrue(individual.membership.omnibus.isEmpty)
        XCTAssertEqual(individual.membership.parts, [PartID(arc: arc.id, number: 4)])
    }

    func testBroadGuideKeepsUnfilledPrintRunEvenWhenAnEbookIsOwned() throws {
        let book = try XCTUnwrap(ShelfReference.fixture.numbers["number:1:1"])
        let owned = row(book.title, format: 2, isbn: book.isbn)
        var filter = GuideFilter()
        filter.shelf.series = 1; filter.first = 1; filter.last = 1
        let projection = GuideProjection(rows: [owned], reference: .fixture)
        let print = projection.report(filter)
        XCTAssertEqual(print.items.first?.formatExplanation, "Print editions only is on. You have no print copy.")
        filter.printOnly = false
        let broad = projection.report(filter)
        let missing = try XCTUnwrap(broad.items.first)
        XCTAssertEqual(print.items.map(\.id), broad.items.map(\.id))
        XCTAssertEqual(missing.formats, ["Print"])
        XCTAssertEqual(missing.explanationLines, ["Missing TNG #1. You selected the TNG numbered range.",
                                                  "Missing a print copy for this run.", "Already owned as E-book"])
        XCTAssertTrue(missing.matches("Already owned as E-book", kind: -1))
        XCTAssertEqual(missing.lines.filter { $0 == "Why is this here?" }.count, 1)
        filter.shelf.format = 0
        XCTAssertEqual(projection.report(filter).items.first?.formatExplanation, "No paperback copy in your collection.")
        filter.shelf.format = 2
        XCTAssertTrue(projection.report(filter).items.isEmpty)
    }

    func testStartedContextWinsWhenBothFormatsGenerateTheSameGap() throws {
        let other = try XCTUnwrap(ShelfReference.fixture.numbers["number:1:2"])
        let projection = GuideProjection(rows: [row(other.title, format: 2, isbn: other.isbn)], reference: .fixture)
        var filter = GuideFilter()
        filter.printOnly = false
        filter.shelf.series = 1
        filter.first = 1
        filter.last = 1
        let item = try XCTUnwrap(projection.report(filter).items.first { $0.id == "number:1:1" })
        XCTAssertEqual(item.why, ["Missing TNG #1. You own other numbered TNG books."])

        filter.shelf.arc = "double-helix"
        let arcGap = try XCTUnwrap(projection.report(filter).items.first)
        XCTAssertTrue(arcGap.why.contains { $0.hasSuffix("You selected this arc.") })
    }

    func testWishlistAloneDoesNotImplyMissingPrintRun() throws {
        let projection = GuideProjection(rows: [row("Unnumbered test novel", format: 2), row("Unnumbered test novel", wish: true)], reference: .fixture)
        var filter = GuideFilter()
        filter.printOnly = false
        let broad = try XCTUnwrap(projection.report(filter).items.first)
        XCTAssertEqual(broad.explanationLines, ["On your wishlist (Paperback)", "Already owned as E-book"])
        filter.printOnly = true
        XCTAssertEqual(projection.report(filter).items.first?.formatExplanation, "Print editions only is on. You have no print copy.")
    }

    func testWishlistForStandaloneIncludesOmnibusWithoutClaimingTheFormatIsMissing() throws {
        let arc = try XCTUnwrap(ShelfReference.fixture.arcs.first { $0.id == "day-of-honor" })
        let part = try XCTUnwrap(arc.parts.first)
        let referenceISBN = try XCTUnwrap(part.isbns.first)
        let series = try XCTUnwrap((part.series ?? arc.series).first)
        let omnibus = row("Day of Honor Omnibus", series: 1, arc: arc.id, part: 0)
        let wish = row(part.title, series: series, wish: true, isbn: referenceISBN, arc: arc.id, part: part.number)
        var filter = GuideFilter()
        filter.shelf.arc = arc.id
        filter.shelf.format = 0
        let item = try XCTUnwrap(GuideProjection(rows: [omnibus, wish], reference: .fixture).report(filter).items.first { !$0.wishes.isEmpty })
        XCTAssertEqual(item.explanationLines, ["On your wishlist (Paperback)", "Already owned as Paperback (omnibus)"])
    }

    func testFilterAndGroupSixHundredShelfRows() {
        // Load reference indexes and build search keys before timing a user's filter change.
        let rows = (0..<600).map { i in
            row("Sample title \(i / 3)", series: i % 2 == 0 ? 1 : 0, format: i % 3, work: "work-\(i / 3)")
        }
        var filter = ShelfFilter()
        filter.series = 1
        filter.sort = .series
        var matched = 0
        var covers = 0
        measure(metrics: [XCTClockMetric()]) {
            let visible = filter.apply(rows, query: "Sample title")
            matched = visible.count
            covers = ShelfGroup.group(visible).count
        }
        XCTAssertEqual(matched, 300)
        XCTAssertEqual(covers, 200)
    }
}
