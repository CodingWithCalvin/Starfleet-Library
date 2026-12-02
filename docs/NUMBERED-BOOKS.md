# Numbered books and missing volumes

## Buying guide

**Buying guide** is a compact shopping list on iPhone and the website. It combines wishlist entries, missing numbered volumes and missing parts of story arcs under the same Series and Format filters. Each row contains the title, number/arc part, desired format and an ISBN reference when available. **Copy buying guide** produces a plain checklist for notes. Wishlist entries come first; duplicate suggestions are combined. The guide does not add wishlist records or mark purchases as owned.

Print books is the default. A specific hardcover wish remains even if you own a paperback. Story arcs default to sets already started in the chosen format; explicitly selecting a story arc includes its gaps even if unstarted. **All series** combines wishlist entries, supported arcs and numbered runs started in the chosen format, using each run's suggested range. Select a main series to set its first/last range. The range applies only to numbered gaps; an empty or invalid range still allows wishlist and arc suggestions. Matching notes are collapsed to keep the list easy to scan.

Unlike the saved-number report, the guide also recognizes verified reference ISBNs, exact reference titles and known arc title variants without changing saved numbers. Unrecognized or ambiguous editions remain flagged for review. Reference ISBNs identify one known edition; a different printing or desired format may have a different ISBN. Supported arcs and numbered ranges are limited to the references below.

The **Main series**, **Story arc / collection** and **Format** filters combine across Collection, Wishlist, Buying guide, gap reports and numbering review on iPhone and the website. For example, TNG + Double Helix + Paperback limits the numbered report to TNG #51–56 within your range and checks paperback ownership. An arc with no main-series numbers produces no numbered slots. The default shopping format is **Print books (paperback + hardcover)**, so ebook and audiobook ownership does not fill a physical collection gap. You can also choose Paperback, Hardcover, E-book, Audiobook, or Any format separately.

Open **Buying guide** on the website or **Missing books / story arcs** from an iPhone shelf. Choose **Numbered series**, a series, a format (or Any format), and an inclusive first/last number. The view counts saved, positive whole-number `BookNumber` values from owned books. Multiple copies of a number count once. Comics and other series do not count. Wishlist entries are labeled **On wishlist**, but remain missing until owned. When a particular format is selected, an owned copy in another format does not fill that gap.

The default ranges are the classic Pocket Books numbered novel lines: TOS 1–97, TNG 1–63, DS9 1–27 and Voyager 1–21. They do not include every novel in those franchises. Other series need a range entered manually unless the catalog already contains a valid number. Adjust the range for the numbering scheme you use; do not mix a trilogy's internal numbers with the main series numbers.

Blank or invalid numbers are shown for review, not inferred from titles. They may be unnumbered releases or incomplete records, so the gap list is provisional until you have checked them. Numbers outside your selected range are reported separately. Reading a gap report never changes catalog data.

## Fill in existing records

- On the website, open an approved edition and choose **Propose correction** to submit an updated series number with publisher evidence.
- Alternatively, open an edition's full editor and select **Fill details from ISBN** at the top. The iPhone editor provides **Look up ISBN** in the same position. Review the number and series before saving. This lookup also refreshes other edition metadata.
- Leave truly unnumbered books blank. Existing numbers are retained when lookup has no reliable numbering result. Proposed changes appear in account libraries after community approval.

## ISBN numbering sources

The shared library embeds `cloudflare/public/numbered-novels.tsv`, an ISBN-to-main-series-number reference containing 208 classic numbered novels. ISBN-10 and equivalent ISBN-13 values match the same record. It uses the numbered-novel tables from these bibliographies, checked November 23, 2026:

- [Star Trek novels — Original Series numbered novels](https://en.wikipedia.org/wiki/List_of_Star_Trek_novels)
- [The Next Generation novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_The_Next_Generation_novels)
- [Deep Space Nine novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_Deep_Space_Nine_novels)
- [Voyager novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_Voyager_novels)

The table stores factual title, series, number and ISBN fields, not source descriptions. Reference tests validate ISBN checksums, uniqueness and complete numbering ranges. Corrections and additional printing ISBNs should cite the edition or a bibliography and preserve exact ISBN matching.

For an ISBN absent from this reference, lookup checks the Open Library edition endpoint (`/isbn/{isbn}.json`) for explicit `series` metadata such as `Star Trek: The Next Generation #21`. This is separate from the [Books API](https://openlibrary.org/dev/docs/api/books) used for title, author, publication and cover metadata. The parser accepts only an unambiguous main-series number; it does not guess from title digits, dates or miniseries names. Many editions lack this field, and reprints/ebooks can have ISBNs absent from the reference. Enter the number manually in those cases.

Optional numbering requests have a short timeout. Missing, malformed or unavailable numbering metadata does not discard an otherwise successful title/author lookup. Reference data is local to the app; no new catalog-hosting service is involved.

## Multi-part story arcs

Select **Story arcs** in the same view to see named parts and owned/missing totals. Main series, Story arc and Format apply here too. **Only sets I own in this format** focuses the all-arcs view on sets you have started; turn it off to browse all supported sets for that franchise. Selecting an individual arc bypasses that restriction. **Only missing parts** hides the owned rows without changing totals. The iPhone shopping list can be copied for use while shopping.

This view uses a separate factual reference instead of the edition's main `BookNumber`. For example, *The First Virtue* is Double Helix part 6 and TNG #56. Neither report rewrites your catalog. An ebook omnibus covers its constituent stories under E-book or Any format, but does not count toward a print collection. Recognized omnibuses are labeled **Owned via omnibus** when they are the only owned editions covering a part. Collectors seeking individual volumes should also check those labels.

The reference contains 56 books/parts across twelve sets: Double Helix (6), The Q Continuum (3), The Genesis Wave (3), Cold Equations (3), A Time to... (9), Millennium (3), Destiny (3), Section 31 (6), Typhon Pact (7 novels plus an ebook novella), The Fall (5), Coda (3) and The Dominion War (4). The Dominion War books 1/3 belong to TNG and 2/4 to DS9; All series shows the entire set. The imported title variant "The Dominion Wars: Call to Action" is recognized as Call to Arms (book 2), verified against the ebook copyright-page ISBN 9780671041052. Related standalone novels and anthologies are not treated as numbered parts of this four-book set. Section 31 entries display **Novel**, not an invented printed sequence. Typhon Pact's **The Struggle Within** displays **Ebook novella** and is excluded from print gaps. Genesis Force is a subsequent standalone sequel, outside the three-volume Genesis Wave set tracked here. Crossover parts are associated with relevant main series; choose All series to see the entire set. Ownership is recognized even if a matching ISBN was filed under another main series.

In native Add/Edit, **Story arc / collection** defaults to **Automatic from ISBN / title**. An explicit arc can have an inferred part, a selected part, or **Complete arc omnibus**; use the last option only when that edition contains every supported part. **No story arc** overrides automatic inference. Arc assignments sync to all apps and appear in edition details. Partial collected editions are not treated as full-set omnibuses. On the website, use the edition’s correction form to propose an arc or part change.

Optional `StoryArcId` and `StoryArcPart` fields preserve compatibility with existing version-2 backups. An empty ID means automatic, `none` disables matching, and part 0 means a full-arc omnibus. A null part means infer from ISBN/title; it does not fill an unknown slot. New main-series enum values are appended after existing IDs. Update all native clients before assigning a new main series: older versions cannot understand those values or preserve newly added metadata when editing.

`cloudflare/public/story-arcs.json` is the single reference used by the browser and embedded in the shared .NET library. Each set includes source links, known ISBNs, title variants, and explicitly recognized omnibus editions. Alongside the bibliographies above, publisher references include the [Double Helix contents](https://www.simonandschuster.com/books/Double-Helix-Omnibus/Peter-David/Star-Trek/9780743473934), [Q books](https://www.simonandschuster.com/p/star-trek-q-books), [Destiny contents](https://www.simonandschuster.net/books/Star-Trek-Destiny/David-Mack/Star-Trek-The-Next-Generation/9781451657241) and [Genesis Wave final volume](https://www.simonandschuster.net/books/The-Star-Trek-The-Next-Generation-The-Genesis-Wave-Book-3/John-Vornholt/Star-Trek-The-Next-Generation/9780743546591).

Explicit arc/part assignments take priority. Automatic matching prefers a verified ISBN, including equivalent ISBN-10/13 forms. Otherwise it accepts exact normalized title variants in an associated franchise, or a unique reference title for Other, including common franchise prefixes and spelled-out/Roman part numbers. It does not use fuzzy substring matching to mark a part owned. Ambiguous titles mentioning a supported arc appear as unmatched for review. Unlisted arcs, foreign-language titles, and unrecognized collected editions may require extending the reference; this is not an exhaustive Star Trek bibliography. Keep each set's internal part IDs contiguous, validate added ISBNs, and cite its contents when adding a set or omnibus. Optional part labels avoid presenting internal IDs as printed book numbers; optional format restrictions exclude digital-only releases from print shopping lists.
