# Starfleet Library

Track Star Trek books and comics in a browser on your phone, tablet or computer. Sign in with your library email and password to open your collection and wishlist. Collections start private. [Open Starfleet Library](https://starfleetlibrary.app/)

## Use it on iPhone

Open Starfleet Library in Safari and choose **Share → Add to Home Screen** for quick access while shopping. [Safari setup](docs/COMMUNITY-LIBRARY.md#signing-in-on-iphone)

## Your library

- Search by title, author or ISBN. Filter by series, story arc, format or publication type and browse covers, cards or a table.
- Keep separate copies and formats of a book. Each copy has its own reading progress, rating and notes. You can also grade each owned paperback or hardcover from Poor to Mint. In cover view, format badges show how many copies you own.
- Choose a public collection address such as `/u/excelsior`. Members can send friend requests from a public shelf or exchange friend codes to connect privately. [Friends and collection sharing](docs/COMMUNITY-LIBRARY.md#friends-and-public-collections)
- Open **Buying Guide → Add from catalog** to save a specific edition by title, author or ISBN. Look for **Wished For** and choose **Edit wish** to update or remove it.
- In **Buying Guide → Configuration**, choose [which series to complete](docs/NUMBERED-BOOKS.md#complete-series) and whether e-books or audiobooks count. Enable **Numbered gaps** or **Story arc gaps** for extra suggestions. Search, filter or print the combined list.
- On your phone, choose **Scan barcode** beside search and allow camera access to check the edition in your hand. You can also type its ISBN. The website shows the formats you own and any wishlist match. [Scanning while shopping](docs/COMMUNITY-LIBRARY.md#scanning-while-shopping)

## Import a spreadsheet

On the website, choose **Import Collection** and download the Excel template. Enter one copy per row with an ISBN or both a title and author. Add format, kind and wishlist status when known. Upload the completed `.xlsx` to add matching approved editions and send unresolved entries for validation. Follow their status in **Your spreadsheet imports**. [Spreadsheet import instructions](docs/COMMUNITY-LIBRARY.md#importing-an-existing-collection)

## Community catalog

The badge beside **Review Submissions** counts proposals that still need your review and spreadsheet entries awaiting validation. It excludes your own proposals and those you’ve reviewed unless you’re an administrator or owner. An import linked to a pending proposal counts only once. The badge disappears when the count reaches zero.

Use **Incomplete Metadata** to find approved editions that need corrections. To focus on TNG novels without covers, choose **The Next Generation (TNG)** under **Series**, **Books** under **Type**, **All novels** under **Publication classification** and **Cover image** under **Missing field**. You can also search by title, author, ISBN, publisher identifier or series. This browser remembers your search and filters separately for each account. **Reset filters** clears the saved choices.

Administrators and owners can export the approved catalog to Excel or import contributed book details under **Book Catalog → Catalog workbook**. Imported editions and corrections enter the review queue. [Working with catalog workbooks](docs/COMMUNITY-LIBRARY.md#catalog-workbooks)

Edition definitions cover officially licensed Star Trek publications, including novels, comics, guides and reference books. Any member can propose a definition or correction. A publisher or license-holder link is optional. Three independent member approvals publish a revision. An administrator or owner can also verify and publish it directly, including their own submission. Approved metadata and artwork are shared across collections. Wishlists, ratings, reading progress and notes stay private. [Accounts and catalog review](docs/COMMUNITY-LIBRARY.md)

Under **Submit a book**, choose **Scan barcode** to fill a draft from the ISBN on your copy. For a comic, keep the small issue barcode in the frame too. You can also type the ISBN or search by title and author. Check the edition before submitting it for review.

When naming a book, use its published wording, a colon before a subtitle, and separate fields for the franchise, story arc and reading order. Book search accepts titles with or without punctuation. [Catalog title standard](docs/COMMUNITY-LIBRARY.md#catalog-title-standard)

## Run or host your own copy

Fork the repository and use .NET 10. The account website and API are in `src/StarfleetLibrary.Server`. For local development they use SQLite. Production uses Azure App Service, SQL, Blob Storage, Key Vault and Communication Services for account email. The deployment guide covers configuring your own subscription, domain, email sender and initial owner. [Azure deployment and local development](infra/azure/README.md)

GitHub Actions tests the website, API and mobile browser experience on pull requests. Once you configure production, the **Azure community service** workflow tests changes pushed to `main`, applies database migrations, deploys the website and API together, and verifies the live release. [Set up automatic production deployment](infra/azure/README.md#automatic-production-deployment)

## Checks

```powershell
dotnet run --project tests/StarfleetLibrary.Core.Tests
dotnet run --project tests/StarfleetLibrary.Server.Tests
node --test tests/retail-decoder.test.mjs
```

The Azure guide includes the Chromium and WebKit browser checks. [Local development and verification](infra/azure/README.md#local-development-and-verification)
