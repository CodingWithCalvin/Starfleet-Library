# Numbered books and missing volumes

## Buying guide

**Buying guide** tells you why each title appears. A wishlist reason identifies a format you requested. A numbered gap identifies the series and missing number. A story-arc gap identifies the missing installment. A title can have several reasons and still appears only once. Wishlist entries come first. Choose **Print this list** for a checklist to take shopping.

Choose **Series**, **Story / arc collection** or **Format** to narrow the list. On a phone, open **Filters** first. **Print editions only** shows paperback and hardcover needs. With **All formats** selected, switching it off keeps those print needs and includes needs from other formats. Owning an ebook can explain why you still see a missing print volume. Choose **E-book** or **Audiobook** to shop specifically for that format. A hardcover on your wishlist still appears if you own the paperback.

**All series** checks numbered runs you have started. Choose a particular series to set an inclusive **First number** and **Last number**. The suggested classic Pocket Books ranges are TOS 1–97, TNG 1–63, DS9 1–27 and Voyager 1–21. You can choose a custom range for other series. When a range is invalid, the guide can still show wishlist and story-arc entries.

For example, selecting The Next Generation, Double Helix and Paperback checks which of the six parts you still need in paperback. The numbered entries for this arc fall within TNG #51–56. Multiple owned copies fill the same slot once. The guide recognizes saved series numbers, reference ISBNs, exact reference titles and known story-arc variants. If it cannot identify a number or arc part, it shows a warning. A reference ISBN identifies one printing, so check the format when shopping.

## Fill in existing records

Open an approved edition, choose **Propose correction** and review **Series** and **Series number**. **Look up ISBN** at the top of the form can fill those fields and refresh other draft metadata. Check the number against your book, then submit the correction for community approval. Leave the series number blank for an unnumbered book. Approved corrections appear in members’ collections.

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

The reference covers 77 installments across 17 arcs. In a crossover, owning a part in one franchise starts the arc for the buying guide. Choose a series to see its missing installments, or **All series** to see the entire crossover. The format filter still applies.

- **Avatar** follows S. D. Perry’s two *Deep Space Nine* novels. Owning *Twist of Faith* covers both parts in that format. [Publisher’s omnibus description](https://www.simonandschuster.com/books/Twist-of-Faith/S-D-Perry/Star-Trek-Deep-Space-Nine/9781416534150)
- **The Left Hand of Destiny** follows Martok in two *Deep Space Nine* novels. Number them as parts 1 and 2 of this arc. **Destiny** is David Mack’s trilogy beginning with *Gods of Night*. [Book One](https://parents.simonandschuster.com/9780743423281) · [Book Two](https://parents.simonandschuster.com/9780743423298)
- **Day of Honor** has four numbered novels in order: *Ancient Blood* (TNG), *Armageddon Sky* (DS9), *Her Klingon Soul* (Voyager) and *Treaty’s Law* (TOS). The Voyager television novelization and the DS9 young-reader book *Honor Bound* have separate companion labels. The complete omnibus covers all six. [Publisher’s table of contents](https://www.simonandschuster.com/books/Day-Of-Honor-Omnibus/Various/Star-Trek/9780743455909)
- **Invasion!** tracks one book each from TOS, TNG, DS9 and Voyager, in that order. *The Final Fury* is both Voyager #9 and the fourth installment of the crossover. [Publisher’s listing](https://www.simonandschuster.com/books/The-Final-Fury/Dafydd-ab-Hugh/Star-Trek-Voyager/9780671040987)
- **Gateways** tracks seven numbered books. *No Man’s Land* is the Voyager installment, book five. *What Lay Beyond* contains the conclusions to the six earlier stories and fills the seventh slot. [Publisher’s description of the finale](https://www.simonandschuster.com/books/Gateways-Book-Seven-What-Lay-Beyond/Diane-Carey/Star-Trek/9780743431132)

Other supported arcs are Double Helix, The Q Continuum, The Genesis Wave, Cold Equations, A Time to..., Millennium, Destiny, Section 31, Typhon Pact, The Fall, Coda and The Dominion War. The Dominion War alternates TNG (books 1 and 3) and DS9 (books 2 and 4). Its reference recognizes “The Dominion Wars: Call to Action” as *Call to Arms* from the ebook copyright-page ISBN 9780671041052. Section 31 entries use the label **Novel**. Typhon Pact’s *The Struggle Within* is an ebook novella and only contributes to digital shopping lists. The Genesis Wave covers the original trilogy. *Genesis Force* is a standalone sequel.

To correct an edition’s arc, open **Propose correction**. **Story / arc collection** defaults to **Infer from references**. Choose a named arc and enter its **Part number** if known, or choose **No story arc** to override automatic matching. Use part 0 for a complete-arc omnibus. Partial collected editions should only claim the parts supported by the reference.

Each set includes source links, known ISBNs, title variants, and explicitly recognized omnibus editions. Alongside the bibliographies above, publisher references include the [Double Helix contents](https://www.simonandschuster.com/books/Double-Helix-Omnibus/Peter-David/Star-Trek/9780743473934), [Q books](https://www.simonandschuster.com/p/star-trek-q-books), [Destiny contents](https://www.simonandschuster.net/books/Star-Trek-Destiny/David-Mack/Star-Trek-The-Next-Generation/9781451657241) and [Genesis Wave final volume](https://www.simonandschuster.net/books/The-Star-Trek-The-Next-Generation-The-Genesis-Wave-Book-3/John-Vornholt/Star-Trek-The-Next-Generation/9780743546591).

Explicit arc/part assignments take priority. Automatic matching prefers a verified ISBN, including equivalent ISBN-10/13 forms. Otherwise it accepts exact normalized title variants in an associated franchise, or a unique reference title for Other, including common franchise prefixes and spelled-out/Roman part numbers. It does not use fuzzy substring matching to mark a part owned. Ambiguous titles mentioning a supported arc appear as unmatched for review. Unlisted arcs, foreign-language titles, and unrecognized collected editions may require extending the reference; this is not an exhaustive Star Trek bibliography. Keep each set's internal part IDs contiguous, validate added ISBNs, and cite its contents when adding a set or omnibus. Optional part labels avoid presenting internal IDs as printed book numbers; optional format restrictions exclude digital-only releases from print shopping lists.
