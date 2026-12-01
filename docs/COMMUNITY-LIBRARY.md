# Accounts and community catalog

This describes the Azure account service and its Windows, iPhone and browser clients. The original paired Cloudflare library remains separate during migration.

## Agreed product rules

- Website, Windows and iPhone use one account and automatically synchronize its collection and wishlist.
- Sign-in uses external providers: Google, Microsoft, Apple and additional configured providers. No local email/password registration.
- Any signed-in member can submit a definition or propose a correction. ISBN lookup supplies a draft, not an approved record or proof of eligibility.
- Only officially licensed Star Trek publications are eligible, including novels, comics, reference books, technical manuals and guides. Narrative canon is not the eligibility test.
- A new definition must be approved before anyone can add it to a collection or wishlist. Pending submissions have their own screen.
- Publication requires three other accounts approving the exact submitted revision. The submitter cannot vote; linked provider identities are still one account.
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
- Azure SQL stores accounts, external identities, definitions, revisions, reviews, personal collection entries and audit history.
- Azure Blob Storage holds approved cover assets and staging uploads. Approved shared covers may be public; user exports and import staging remain private.
- Secrets and production signing/data-protection material stay in Azure-managed configuration/storage. Native app binaries contain no provider secrets.
- Social sign-in uses established ASP.NET Core authentication handlers. Accounts are identified by provider and stable subject, never by display name. Linking another provider requires an already authenticated account; matching email addresses alone must not merge libraries.
- Personal libraries use account-private hosted storage, with encryption in transit/at rest and service access for synchronization. This differs from the old device-key encrypted vault; the migration must state that distinction clearly. The shared bibliographic catalog is intentionally public.

## Catalog and administration screens

- Everyone can browse approved definitions, edition details, licensing references and approved revision history without seeing anyone's personal copies.
- Members can add approved editions, submit revisions, compare changes, review evidence and report problems. Their submissions and reviewer feedback have a separate view.
- Administrators can inspect all definitions (including pending and withdrawn records), audit history and reports. They may reject unsuitable submissions or withdraw an approved definition with a recorded reason. Withdrawal preserves existing personal records and prevents new additions.
- The initial catalog import has its own administration section. The approval exception cannot be reopened after the one-time import closes.
- Owners can appoint administrators and suspend abusive accounts. The first owner must be explicitly granted through the Azure database administration tool after signing in. The first public visitor never receives owner access automatically.
- Owner and administrator screens expose shared catalog data, moderation records and account roles. They do not expose personal collection notes, reading history or copy counts.

Deployment instructions are in [the Azure guide](../infra/azure/README.md).

## Importing an existing collection

In desktop Settings, **Export catalog backup** produces a JSON catalog. **Export library with covers** produces ZIP files with the same records and available local cover images. Large libraries split into multiple parts in the selected folder to stay within the upload limit; upload each part. Neither export changes the original library or includes account credentials or sync keys.

Sign in to the website and choose **Import collection**. Upload the JSON or ZIP to create a private preview. Exact ISBN matches are ready only when the shared definition is approved and its format and publication kind match the original copy. An ebook with a print edition's ISBN is flagged for review. Title matches are suggestions that require a choice.

Use **Review match** to select the correct approved edition or submit a definition using the original metadata and included cover. New definitions require eligibility evidence and normal community approval. An administrator can use the separately audited initial-catalog exception while the one-time import is open.

**Import ready copies** preserves individual copies, collection/wishlist status, notes, rating, reading progress and dates. Repeating an import skips previously imported source identifiers, including across different backup files; it does not overwrite later edits or resurrect deleted copies. Saved previews remain private to their uploader, including from other administrators. Discarding a preview keeps already imported copies.

JSON files are limited to 10 MB; ZIP transfers to 100 MB, 5,000 copies and 5 MB per cover. ZIP files are read without extracting paths to disk, and images are validated and re-encoded before storage. Uploaded artwork does not replace an approved shared cover without a reviewed definition change.

## Signing in on Windows and iPhone

On Windows, open **Settings → Your library account → Sign in**. On iPhone, tap **Account → Sign in**. The app opens the system browser. Sign in using an enabled social provider, compare the short connection code with the app, approve, then return to the app. No pairing code or password needs copying between devices. Provider availability depends on the deployment's OAuth configuration.

Collection, Wishlist and Buying guide use that account's downloaded copies. **Add** searches approved editions by title or ISBN; scanning an ISBN on iPhone checks your current copies and can search the shared catalog. Each addition is a separate copy. **Edit your copy** changes private shelf, reading status, progress, rating and notes. **Propose book or cover correction** opens the shared definition on the website for community review.

The account library stays usable offline after synchronization. Personal edits are queued on disk and retried; conflicting changes require a choice. Native credentials use Windows user data protection or the iPhone's device-only Keychain. Account sessions expire after 30 days and can be revoked through the website. Sign in again to resume syncing saved edits.

Original local/paired libraries are not uploaded or replaced by signing in. They remain available through **Open original local library** on Windows or **Open original paired library** on iPhone. Export from the original Windows library and use the website's import preview to migrate. Every account and service has its own local cache; signing out preserves unsent changes for that account and does not reveal a different account's cached library.

## Migration and release order

1. Implement and test account isolation, revision approval and collection references locally. Provision a separate Azure environment and configure providers.
2. Add sign-in, account-specific offline caches, shared-catalog search, submissions and review flows to the browser and native clients. Preserve existing search, layouts, filters, barcode scanning and buying guides.
3. Generate a read-only migration report from the existing library: copies, candidate works/editions, ISBN matches, unresolved formats, missing identifiers and cover checksums. Keep a local backup.
4. Review unresolved matches, bootstrap-approve the initial definitions, import personal records into the chosen signed-in account, and verify counts/content/covers against the source. Import keys make retries idempotent.
5. Verify the same account in all clients before switching the default service address. Keep the Cloudflare service and original local catalog available for rollback until the replacement is verified. Retiring/deleting the old service is a separate final action.

## Required acceptance checks

- A second account cannot read, change, export or delete the first account's collection, even with guessed identifiers.
- No pending/rejected definition can be added, including through a direct API call or offline replay.
- Self-votes and duplicate votes cannot advance approval; concurrent third votes publish once.
- Changing proposal content invalidates prior votes; stale proposals cannot replace newer metadata.
- Approved metadata/cover changes appear in existing collections without changing duplicate-copy counts, notes or reading history.
- Initial-catalog approval requires an administrator, an open bootstrap import and an audit reason; it cannot approve later edits.
- Switching accounts never exposes the previous account's local cache or uploads its offline changes.
- Provider cancellation/failure, revoked sessions and expired native sign-in requests fail cleanly.
- Import retries neither duplicate copies nor silently combine ambiguous editions.

## References

- [ASP.NET Core external providers](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/?view=aspnetcore-10.0)
- [Apple provider configuration](https://developer.apple.com/documentation/signinwithapple/configuring-your-environment-for-sign-in-with-apple)
- [Azure SQL free-tier constraints](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier?view=azuresql)
- [Azure Container Apps billing](https://learn.microsoft.com/en-us/azure/container-apps/billing)
