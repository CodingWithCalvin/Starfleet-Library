# Accounts and community catalog

This describes the Azure account service and the website and native iPhone app. The original paired Cloudflare library remains separate during migration.

## Agreed product rules

- The website and iPhone app use one account and automatically synchronize its collection and wishlist.
- Register with an email address. The verification link lets the mailbox owner choose a password. The same credentials work on the website and iPhone.
- Any signed-in member can submit a definition or propose a correction. ISBN lookup supplies a draft, not an approved record or proof of eligibility.
- Only officially licensed Star Trek publications are eligible, including novels, comics, reference books, technical manuals and guides. Narrative canon is not the eligibility test.
- A new definition must be approved before anyone can add it to a collection or wishlist. Pending submissions have their own screen.
- Publication requires three other accounts approving the exact submitted revision. The submitter cannot vote.
- An administrator may approve the initial imported catalog. This exception is restricted to an explicitly opened bootstrap import, records a reason and evidence, and is disabled when the import closes.
- Later approved changes flow to every collection referencing that definition. Pending changes leave the last approved metadata visible.
- Use the **Starfleet Library** Azure subscription. Deployment identifiers and secrets belong in deployment configuration, not this public repository.

## Data boundaries

A work identifies a story/publication independently of its title spelling. An edition definition identifies a particular format/edition and its bibliographic metadata, cover and evidence. ISBN-10 and ISBN-13 equivalents share a canonical ISBN-13 key. Comics and publications without ISBNs can use publisher/issue identifiers and an official source; do not invent ISBNs. Print and ebook editions remain separate and reference the same work where appropriate.

Each personal collection item references an approved edition. Separate items preserve duplicate copies, ownership/wishlist status, reading progress, ratings, notes and dates. Personal fields never become community metadata. Account isolation is enforced by the API, including image access, exports, background synchronization and local caches.

Shared catalog revisions are immutable. Votes belong to a revision, and editing a pending submission creates a replacement revision with no inherited votes. Publication checks the base revision inside a database transaction; competing approved edits must be rebased and reviewed instead of overwriting one another. Definition removal or merging must retain an audit trail and preserve ownership records.

Official publisher/license-holder evidence is required. A title containing “Star Trek”, an ISBN lookup result or an automated classification alone is insufficient. Reviewers confirm both eligibility and metadata. Suspicious/off-topic submissions can be reported for moderation. Source URLs are references; arbitrary submitted URLs must not be fetched by the backend.

## Azure implementation

- ASP.NET Core .NET 10 service hosts the website and shared API.
- Azure SQL stores accounts, password hashes, definitions, revisions, reviews, personal collection entries and audit history.
- Azure Blob Storage holds approved cover assets and staging uploads. Approved shared covers may be public; user exports and import staging remain private.
- Secrets and production signing/data-protection material stay in Azure-managed configuration/storage. Password entry takes place on the hosted website.
- Each library belongs to a stable member ID. An existing signed-in member can set up an email and password on Account and keep their collection, roles and review history. Password recovery uses a single-use link emailed to the verified address.
- Personal libraries use account-private hosted storage, with encryption in transit/at rest and service access for synchronization. This differs from the old device-key encrypted vault; the migration must state that distinction clearly. The shared bibliographic catalog is intentionally public.

## Catalog and administration screens

- Everyone can browse approved definitions, edition details, licensing references and approved revision history without seeing anyone's personal copies.
- Members can add approved editions, submit revisions, compare changes, review evidence and report problems. Their submissions and reviewer feedback have a separate view.
- Administrators can inspect all definitions (including pending and withdrawn records), audit history and reports. They may reject unsuitable submissions or withdraw an approved definition with a recorded reason. Withdrawal preserves existing personal records and prevents new additions.
- The initial catalog import has its own administration section. The approval exception cannot be reopened after the one-time import closes.
- Owners can appoint administrators and suspend abusive accounts. The first owner must be explicitly granted through the Azure database administration tool after signing in. The first public visitor never receives owner access automatically.
- Owner and administrator screens expose shared catalog data, moderation records and account roles. They do not expose personal collection notes, reading history or copy counts.

Deployment instructions are in [the Azure guide](../infra/azure/README.md).

## Friends and public collections

Open **Friends** on the website or **Account → Friends and sharing** on iPhone. Give someone your friend code or enter theirs and choose **Send friend request**. Once the recipient accepts, both members can view each other’s owned books, covers, formats and copy counts. Either person can remove the friendship.

Choose **Make collection public** for a read-only link that anyone can open. To make the address easier to remember, choose a **Public handle**, such as `excelsior`, and save it. Your link will look like `/u/excelsior`. Your existing generated link also works while sharing is on. Turning sharing off disables both addresses and reserves the handle for you. Turning it back on restores your named address and generates a fresh random link.

When you visit another member’s public collection, choose **Add friend** to send them a request. They can accept it in **Friends**. For a private collection, exchange friend codes as before.

Shared views show the member’s display name and owned editions from the approved catalog. Wishlists, notes, ratings, reading progress and dates stay private. A friend’s collection is available online on iPhone and is kept separate from your own offline library.

## Scanning while shopping

Open Collection, Wishlist, Buying guide or Book catalog on your phone and tap **Scan barcode** beside search. Allow the camera and point it at the ISBN barcode. You can also enter a printed ISBN-10 or ISBN-13, including its hyphens and any final X. The website reads camera frames on the device and sends the decoded number to Starfleet Library for an online catalog lookup.

Sign in to see how many copies of the scanned edition you own, whether it is on your wishlist, and any other editions of that work in your library. If the ISBN is missing from the catalog, **Check other editions** looks up its title and author through Open Library and suggests possible matches in your collection and wishlist. You can also search by title or submit the edition for community approval.

If a paperback has a store UPC on the back, check inside its front cover for the ISBN. Comics can share a UPC across issues. Include the small barcode to the right in the camera frame and compare the issue and variant on the result.

## Importing an existing collection

1. Sign in to the website and choose **Import collection → Download the Excel template**.
2. Enter one copy per row on the first worksheet. An ISBN-10 or ISBN-13 identifies an edition. If you have no ISBN, enter both **Title** and **Author**. Save ISBNs as text to preserve leading zeros.
3. Fill in the format and kind when known. Formats include Paperback, Hardcover, Ebook and Audiobook. Kinds are Book and Comic. Set **Ownership** to Wishlist for books you want, or leave it blank for Owned. **Notes** are private to your account. If updating a recurring source list, keep each copy’s unique **Source ID** (UUID) across uploads.
4. Save as `.xlsx` with plain values. Uploads accept up to 5 MB and 5,000 copies. Choose **Import workbook** to see how many copies were added, queued or previously imported.

Approved edition matches go directly to Collection or Wishlist. Under **Your spreadsheet imports**, **Needs validation** means the edition must be identified. **Awaiting approval** means a definition is under review. The copy appears in your account on all devices when its edition is approved or an administrator matches it to an existing approved edition.

On **Review submissions → Spreadsheet validation**, members can check the supplied book information, prepare a definition, and provide a publisher or license-holder link explaining its eligibility. Three other members must approve a new definition. An administrator can also match an approved edition or decline an entry with a reason. The uploader sees that reason beside **Declined** in their import history. Reviewers see bibliographic details. Personal notes and shelf choices stay private.

An older preview saved before spreadsheet imports became available can still be opened under **Earlier saved previews** and finished using **Import ready copies**.

## Signing in on iPhone

On iPhone, tap **Account → Sign in**. The app opens the system browser. Sign in with your library email and password, compare the short connection code with the app, approve, then return to the app. No pairing code or password needs copying between devices.

Collection, Wishlist and Buying guide use that account's downloaded copies. **Add** searches approved editions by title or ISBN; scanning an ISBN on iPhone checks your current copies and can search the shared catalog. Each addition is a separate copy. **Edit your copy** changes private shelf, reading status, progress, rating and notes. **Propose book or cover correction** opens the shared definition on the website for community review.

The account library stays usable offline after synchronization. Personal edits are queued on disk and retried; conflicting changes require a choice. Native credentials use the iPhone's device-only Keychain. Account sessions expire after 30 days and can be revoked through the website. Sign in again to resume syncing saved edits.

An existing paired library stays on the iPhone and remains available through **Open original paired library**. To bring books into your account, use the Excel template on the website’s **Import collection** page. Every account and service has its own local cache; signing out preserves unsent changes for that account and does not reveal a different account's cached library.

## Migration and release order

1. Implement and test account isolation, revision approval and collection references locally. Provision a separate Azure environment and configure account email delivery.
2. Add sign-in, account-specific offline caches, shared-catalog search, submissions and review flows to the browser and native clients. Preserve existing search, layouts, filters, barcode scanning and buying guides.
3. Generate a read-only migration report from the existing library: copies, candidate works/editions, ISBN matches, unresolved formats, missing identifiers and cover checksums. Keep a local backup.
4. Review unresolved matches, bootstrap-approve the initial definitions, import personal records into the chosen signed-in account, and verify counts/content/covers against the source. Import keys make retries idempotent.
5. Verify the same account in all clients before switching the default service address. Keep the Cloudflare service and original local catalog available for rollback until the replacement is verified. Retiring/deleting the old service is a separate final action.

## Required acceptance checks

- A second account needs an accepted friendship or active public link to see the shared view. Only the owner can read private copy details, edit or export their library.
- No pending/rejected definition can be added, including through a direct API call or offline replay.
- Self-votes and duplicate votes cannot advance approval; concurrent third votes publish once.
- Changing proposal content invalidates prior votes; stale proposals cannot replace newer metadata.
- Approved metadata/cover changes appear in existing collections without changing duplicate-copy counts, notes or reading history.
- Initial-catalog approval requires an administrator, an open bootstrap import and an audit reason; it cannot approve later edits.
- Switching accounts never exposes the previous account's local cache or uploads its offline changes.
- Expired or reused verification and recovery links are rejected. Resetting the password invalidates previous sessions.
- Import retries neither duplicate copies nor silently combine ambiguous editions.

## References

- [Azure SQL free-tier constraints](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier?view=azuresql)
- [Azure Container Apps billing](https://learn.microsoft.com/en-us/azure/container-apps/billing)
