# Starfleet Library

Track Star Trek books and comics on the website and in the native iPhone app. Sign in to keep your collection and wishlist in sync. Collections start private. [Starfleet Library](https://starfleetlibrary.app/)

## Your library

- Search by title, author or ISBN. Filter by series, story arc, format or publication type and browse covers, cards or a table.
- Keep separate copies and formats of a book. Each copy has its own reading progress, rating and notes. In cover view, format badges show how many copies you own.
- Choose a public collection address such as `/u/excelsior`. Members can send friend requests from a public shelf or exchange friend codes to connect privately. [Friends and collection sharing](docs/COMMUNITY-LIBRARY.md#friends-and-public-collections)
- Use the buying guide to combine wishlist entries, gaps in numbered series and missing story-arc parts. Select a format when shopping for a specific edition. The browser can print the buying guide and wishlist. [Numbered books and missing volumes](docs/NUMBERED-BOOKS.md)
- On your phone, choose **Scan barcode** beside search to check the edition in your hand. The website shows the formats you own and any wishlist match. In iPhone Safari, use **Share → Add to Home Screen → Open as Web App** for quick access. [Scanning while shopping](docs/COMMUNITY-LIBRARY.md#scanning-while-shopping)

## Import a spreadsheet

On the website, choose **Import collection** and download the Excel template. Enter one copy per row with an ISBN or both a title and author. Add format, kind and wishlist status when known. Upload the completed `.xlsx` to add matching approved editions and send unresolved entries for validation. Follow their status in **Your spreadsheet imports**. [Spreadsheet import instructions](docs/COMMUNITY-LIBRARY.md#importing-an-existing-collection)

## Community catalog

Edition definitions cover officially licensed Star Trek publications, including novels, comics, guides and reference books. Any member can propose a definition or a correction with a publisher or license-holder reference. Three other members must approve the revision. Approved metadata and artwork are shared across collections. Wishlists, ratings, reading progress and notes stay private. [Accounts and catalog review](docs/COMMUNITY-LIBRARY.md)

## Run or host your own copy

Fork the repository and use .NET 10. The account website and API are in `src/StarfleetLibrary.Server`. For local development they use SQLite. Production uses Azure App Service, SQL, Blob Storage, Key Vault and Communication Services for account email. The deployment guide covers configuring your own subscription, domain, email sender and initial owner. [Azure deployment and local development](infra/azure/README.md)

GitHub Actions builds and tests the server and uses hosted Macs for native iPhone builds. In your fork’s **Actions** tab, choose **iPhone sideload IPA** for a phone-installable artifact or **Native iPhone** for a simulator build. The signed distribution workflow is also documented in the [iPhone build guide](docs/NATIVE-IOS.md).

## Fork and use your own Cloudflare account

The legacy encrypted single-library service in `cloudflare/` is available for existing paired iPhone libraries. It provides a Worker-based reader with optional public access. The community catalog, email accounts, spreadsheet imports and approval workflow use the Azure account service.

1. In your fork, run `npm ci` and copy `cloudflare/wrangler.example.jsonc` to `cloudflare/wrangler.jsonc`. The latter file is ignored by Git. Set your account ID and Worker name there. [Example configuration](cloudflare/wrangler.example.jsonc)
2. Run `npx wrangler login` and `npx wrangler whoami` to check the account. Create your D1 database and R2 cover bucket. Use the returned database ID and your chosen resource names in the local configuration. Keep the `DB`, `BUCKET` and `ASSETS` binding names.
3. Apply the schema and deploy using your local configuration. If continuing an existing vault, use its vault ID, device-token hash and recovery code. Configure `VAULT_ID` and `DEVICE_TOKEN_HASHES` as Worker secrets. Keep the existing encryption key and write token with the paired device.

```powershell
npx wrangler d1 create starfleet-library-private --config cloudflare/wrangler.jsonc --update-config=false
npx wrangler r2 bucket create starfleet-library-private-covers --config cloudflare/wrangler.jsonc --update-config=false
# Update the local config with the resource names and returned D1 ID before applying migrations.
npx wrangler d1 migrations apply DB --remote --config cloudflare/wrangler.jsonc
npx wrangler secret put VAULT_ID --config cloudflare/wrangler.jsonc
npx wrangler secret put DEVICE_TOKEN_HASHES --config cloudflare/wrangler.jsonc
npm run deploy
```

With private mode enabled, the Worker reader uses the library password set during pairing. Existing paired iPhone installations can continue using their connection. Public browsing is optional and exposes the published catalog fields and covers. Keep the R2 bucket private and store your recovery code outside the repository.

## Checks

```powershell
dotnet run --project tests/StarfleetLibrary.Core.Tests
dotnet run --project tests/StarfleetLibrary.Server.Tests
npm ci
npm test
```

The [Azure guide](infra/azure/README.md#local-development-and-verification) includes browser test setup. The [iPhone guide](docs/NATIVE-IOS.md#github-hosted-mac-builds) covers simulator and device builds.
