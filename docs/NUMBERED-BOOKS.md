# Numbered books and missing volumes

## Buying guide

**Buying guide** tells you why each title appears. A wishlist reason identifies a format you requested. A numbered gap identifies the series and missing number. A story-arc gap identifies the missing installment. A title can have several reasons and still appears only once. Wishlist entries come first. Choose **Print this list** for a checklist to take shopping.

Choose **Series**, **Story / arc collection** or **Format** to narrow the list. On a phone, open **Filters** first. **Print editions only** shows paperback and hardcover needs. With **All formats** selected, switching it off keeps those print needs and includes needs from other formats. Owning an ebook can explain why you still see a missing print volume. Choose **E-book** or **Audiobook** to shop specifically for that format. A hardcover on your wishlist still appears if you own the paperback.

**All series** checks numbered runs you have started. Choose a particular series to set an inclusive **First number** and **Last number**. The suggested classic Pocket Books ranges are TOS 1–97, TNG 1–63, DS9 1–27 and Voyager 1–21. You can choose a custom range for other series. When a range is invalid, the guide can still show wishlist and story-arc entries.

For example, selecting The Next Generation, Double Helix and Paperback checks which of the six parts you still need in paperback. The numbered entries for this arc fall within TNG #51–56. Multiple owned copies fill the same slot once. The guide recognizes saved series numbers, reference ISBNs, exact reference titles and known story-arc variants. If it cannot identify a number or arc part, it shows a warning. A reference ISBN identifies one printing, so check the format when shopping.

## Fill in existing records

Open an approved edition, choose **Propose correction** and review **Series** and **Series number**. **Look up ISBN** at the top of the form can fill those fields and refresh other draft metadata. Review the full draft, supply publisher evidence and submit it for community approval. Leave the series number blank for an unnumbered book. Approved corrections appear in members’ collections.

## ISBN numbering sources

The numbered-novel reference covers ISBNs and series numbers for 208 classic numbered novels. ISBN-10 and equivalent ISBN-13 values match the same record. It uses the numbered-novel tables from these bibliographies, checked November 23, 2026:

- [Star Trek novels — Original Series numbered novels](https://en.wikipedia.org/wiki/List_of_Star_Trek_novels)
- [The Next Generation novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_The_Next_Generation_novels)
- [Deep Space Nine novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_Deep_Space_Nine_novels)
- [Voyager novels](https://en.wikipedia.org/wiki/List_of_Star_Trek:_Voyager_novels)

The table stores factual title, series, number and ISBN fields, not source descriptions. Reference tests validate ISBN checksums, uniqueness and complete numbering ranges. Corrections and additional printing ISBNs should cite the edition or a bibliography and preserve exact ISBN matching.

For an ISBN absent from this reference, lookup checks the Open Library edition endpoint (`/isbn/{isbn}.json`) for explicit `series` metadata such as `Star Trek: The Next Generation #21`. This is separate from the [Books API](https://openlibrary.org/dev/docs/api/books) used for title, author, publication and cover metadata. The parser accepts only an unambiguous main-series number; it does not guess from title digits, dates or miniseries names. Many editions lack this field, and reprints/ebooks can have ISBNs absent from the reference. Enter the number manually in those cases.

A lookup can supply a title and author even if the numbering request times out or the publisher hasn’t supplied a series number.

## Multi-part story arcs

In **Buying guide → Filters**, select a **Story / arc collection** to see its missing parts, including sets you have yet to start. With **All story arcs**, the guide suggests gaps in sets you have started in the selected format. Choose **All series** when checking a crossover set.

Story-arc parts have their own numbering. For example, *The First Virtue* is Double Helix part 6 and TNG #56. A recognized complete omnibus can fill the parts it contains when its format matches your shopping filters. An ebook omnibus still leaves gaps in a paperback search.

The reference contains 56 books/parts across twelve sets: Double Helix (6), The Q Continuum (3), The Genesis Wave (3), Cold Equations (3), A Time to... (9), Millennium (3), Destiny (3), Section 31 (6), Typhon Pact (7 novels plus an ebook novella), The Fall (5), Coda (3) and The Dominion War (4). The Dominion War books 1/3 belong to TNG and 2/4 to DS9; All series shows the entire set. The title variant "The Dominion Wars: Call to Action" is recognized as Call to Arms (book 2), verified against the ebook copyright-page ISBN 9780671041052. Related standalone novels and anthologies are not treated as numbered parts of this four-book set. Section 31 entries display **Novel**, not an invented printed sequence. Typhon Pact's **The Struggle Within** displays **Ebook novella** and is excluded from print gaps. Genesis Force is a subsequent standalone sequel, outside the three-volume Genesis Wave set tracked here. Crossover parts are associated with relevant main series; choose All series to see the entire set. Ownership is recognized even if a matching ISBN was filed under another main series.

To correct an edition’s arc, open **Propose correction**. **Story / arc collection** defaults to **Infer from references**. Choose a named arc and enter its **Part number** if known, or choose **No story arc** to override automatic matching. Use part 0 for a complete-arc omnibus. Partial collected editions should only claim the parts supported by the reference.

Each set includes source links, known ISBNs, title variants, and explicitly recognized omnibus editions. Alongside the bibliographies above, publisher references include the [Double Helix contents](https://www.simonandschuster.com/books/Double-Helix-Omnibus/Peter-David/Star-Trek/9780743473934), [Q books](https://www.simonandschuster.com/p/star-trek-q-books), [Destiny contents](https://www.simonandschuster.net/books/Star-Trek-Destiny/David-Mack/Star-Trek-The-Next-Generation/9781451657241) and [Genesis Wave final volume](https://www.simonandschuster.net/books/The-Star-Trek-The-Next-Generation-The-Genesis-Wave-Book-3/John-Vornholt/Star-Trek-The-Next-Generation/9780743546591).

Explicit arc/part assignments take priority. Automatic matching prefers a verified ISBN, including equivalent ISBN-10/13 forms. Otherwise it accepts exact normalized title variants in an associated franchise, or a unique reference title for Other, including common franchise prefixes and spelled-out/Roman part numbers. It does not use fuzzy substring matching to mark a part owned. Ambiguous titles mentioning a supported arc appear as unmatched for review. Unlisted arcs, foreign-language titles, and unrecognized collected editions may require extending the reference; this is not an exhaustive Star Trek bibliography. Keep each set's internal part IDs contiguous, validate added ISBNs, and cite its contents when adding a set or omnibus. Optional part labels avoid presenting internal IDs as printed book numbers; optional format restrictions exclude digital-only releases from print shopping lists.
