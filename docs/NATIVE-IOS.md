# Native iPhone app and private sync

The mobile project targets `net10.0-ios` with Uno's native UIKit renderer. It contains Collection and Wishlist, local file persistence, format ribbons, filters, edition editing and native AVFoundation camera barcode scanning. ISBNs check existing editions before lookup or adding another copy. UPC/EAN codes without an ISBN can be read but require a title/ISBN search to identify the book. Camera frames never leave the device. Camera permission denial, cancellation and app backgrounding stop camera use; manual ISBN entry remains available.

## Azure account sign-in

The community edition uses **Account → Sign in**. Complete provider sign-in in the system browser, verify the short connection code, approve, and return to the app. Your account's Collection, Wishlist and Buying guide download automatically and remain usable offline. See [the account and migration guide](COMMUNITY-LIBRARY.md#signing-in-on-windows-and-iphone).

The original paired library remains available through **Account → Open original paired library**. The Cloudflare pairing instructions below apply to that original mode. Signing in to an Azure account does not import or delete the paired library.

## GitHub-hosted Mac builds

`.github/workflows/ios.yml` builds on GitHub's `macos-26` runners, with Xcode 26.6 and the .NET 10.0.302.1 iOS workload set pinned together. Pushes to main build a Release/AOT simulator application, with LLVM optimization disabled only for simulator builds to shorten CI compilation. The simulator bundle uses local ad-hoc code signing and verifies its signature; no Apple account or provisioning profile is needed for this. The workflow allows time for the simulator's first boot, installs and launches the app, checks that its process stays running, and captures a screenshot. The application ZIP is uploaded before the launch check so it remains available if simulator startup fails; screenshots and startup diagnostics are separate artifacts. The application artifact is for a Mac simulator, not installation on an iPhone. Signed device builds retain the default Release optimization.

An Apple Developer membership is required for TestFlight distribution. Once enrolled, register `com.calvin.starfleetlibrary.mobile`, create the distribution certificate/profile and add these GitHub Actions secrets: `IOS_CERTIFICATE_P12_BASE64`, `IOS_CERTIFICATE_PASSWORD`, `IOS_PROVISION_PROFILE_BASE64`, `IOS_KEYCHAIN_PASSWORD`, `IOS_SIGNING_IDENTITY`, and `IOS_PROFILE_NAME`. Run the workflow with `signed=true` to produce an IPA for TestFlight upload. No signing material belongs in source control. The workflow currently produces the signed artifact; automatic App Store Connect upload can be configured after enrollment.

If GitHub cannot allocate an ARM Mac runner, start either iPhone workflow manually and choose **runner → macos-26-intel**. It uses the same pinned Xcode and iOS workload. Simulator builds and tests use the selected Mac's architecture; when reusing a `simulator_run` artifact, select the same runner architecture that built it. Device IPAs always target ARM64 iPhones regardless of the build Mac.

On this Windows PC, `dotnet build src/StarfleetLibrary.Mobile/StarfleetLibrary.Mobile.csproj -f net10.0-ios -p:EnableCodeSigning=false` checks native C#/XAML compilation. The Mac workflow performs the actual Apple application build. `-p:MobileWindowsPreview=true` builds the same mobile interface as a Windows app for layout testing; it does not test the iPhone camera.

## Sideload on your iPhone from Windows

The **iPhone sideload IPA** workflow (`.github/workflows/ios-sideload.yml`) runs on relevant pushes to main and can also be started with **Actions → iPhone sideload IPA → Run workflow**. It uses the same hosted Mac toolchain to publish a Release/AOT **ios-arm64** device build. LLVM optimization is disabled for faster personal-test builds. Apple signing and provisioning are deferred to Sideloadly on your PC; this workflow needs no Apple account or signing secrets.

CI checks the IPA's ZIP integrity, Payload structure, bundle identifier, iPhoneOS manifest, and ARM64 executable's iOS platform. A successful build uploads **Starfleet-Library-iPhone-Sideload** for 30 days. The artifact contains `StarfleetLibrary-Sideload.ipa` and its SHA-256 checksum. This verifies the package, not installation, camera scanning, or private sync on a physical phone.

1. Download **Starfleet-Library-iPhone-Sideload** from a successful workflow run and extract the downloaded ZIP. Use the `.ipa` inside it, not the simulator ZIP from **Native iPhone**.
2. Install [Sideloadly](https://sideloadly.io/) for Windows and the Apple prerequisites linked on its official download page.
3. Connect the iPhone by USB, unlock it, and accept **Trust This Computer**.
4. Select `StarfleetLibrary-Sideload.ipa` in Sideloadly, select your phone, and sign in with your Apple account there. Start installation. Apple credentials are entered locally in Sideloadly, not in this repository or GitHub Actions.
5. Follow the phone's trust prompts. On iOS 16 or later, enable **Settings → Privacy & Security → Developer Mode** and restart when prompted. If needed, trust your developer identity under **Settings → General → VPN & Device Management**.
6. Open Starfleet Library. In desktop Settings, choose **Connect iPhone**. On the phone, open the connection control, choose **Scan QR code**, point the camera at the desktop QR code, then select **Connect**. The IPA contains no pairing credentials or personal catalog.

Free-account apps need refreshing every **7 days**, with a limit of **3 sideloaded apps**. Sideloadly can refresh automatically when the PC is running and the phone is reachable over USB or configured Wi-Fi. For updates and refreshes, keep the same Apple account and bundle identifier and install over the existing app to preserve its local data. See [Sideloadly's setup and refresh FAQ](https://sideloadly.io/faq).

## Cloudflare service

For a new installation or fork, follow the [README's Cloudflare setup guide](../README.md#fork-and-use-your-own-cloudflare-account) to select your own account, provision resources, generate credentials, and pair your apps.

The standalone Worker in `cloudflare/worker.js` authenticates native catalog and cover requests itself. Its root address also serves a read-only browser reader, with a choice of public browsing or private password sign-in; see [browser access](../README.md#open-your-library-in-a-browser). D1 stores encrypted payloads and browser authentication data. R2 stores encrypted covers under keyed identifiers. Optional public mode adds a limited catalog and separate public cover copies, excluding notes, ratings, reading history, and credentials. Updated native apps publish these copies during sync only when the service enables public mode. The R2 bucket stays private and the Worker serves the permitted public objects. There is no ChatGPT identity or Sites dispatch dependency. The native iPhone app remains available for editing, offline access, and camera scanning.

The app encrypts metadata, notes, tombstones and cover references with AES-256-GCM before upload. Covers are encrypted separately. Fresh random nonces are used for every encryption; authenticated context binds entries to the vault, edition ID and revision, and covers to their keyed identifier. The plaintext encryption key is never sent to Cloudflare; optional browser password setup stores a password-encrypted copy so another browser can unlock it locally. Cloudflare can still observe request timing, opaque object IDs, revision numbers and encrypted sizes. Device tokens authenticate HTTPS requests; the Worker stores only SHA-256 token hashes. Removing a hash from its secret revokes that token and browser access created from it. A stolen pairing code grants both access and decryption; keep a recovery copy in a password manager.

Windows protects its configuration with the current user's Windows data protection. iPhone stores it in non-synchronizing, device-only Keychain storage. Local catalogs and covers live in each application's private data directory and remain usable offline. Lookup of a new ISBN contacts Open Library only when explicitly requested.

Copy `cloudflare/wrangler.example.jsonc` to `cloudflare/wrangler.jsonc` once, unless you already have a local config. Replace the example's all-zero account ID in that ignored local file with your own account ID, then provision resources with Wrangler:

```powershell
npx wrangler login
npx wrangler d1 create starfleet-library-private --config cloudflare/wrangler.jsonc --update-config=false
npx wrangler r2 bucket create starfleet-library-private-covers --config cloudflare/wrangler.jsonc --update-config=false
# Replace the all-zero D1 ID in your local cloudflare/wrangler.jsonc with the returned ID.
npx wrangler d1 migrations apply DB --remote --config cloudflare/wrangler.jsonc
```

Initialize the desktop connection using `tools/StarfleetLibrary.SyncSetup initialize https://YOUR-WORKER.workers.dev/`. It generates the encryption key and device token locally, saves them encrypted for your Windows user, and prints only `VAULT_ID` and `DEVICE_TOKEN_HASHES`. Configure those two Worker secrets with `wrangler secret put --config cloudflare/wrangler.jsonc`, then deploy with `npm run deploy`. The service fails closed until configured. Do not enable public R2 access. The Worker receives the access token over HTTPS to authenticate requests and stores its hash in configuration; it never receives the plaintext encryption key.

Run `SyncSetup sync` to back up and seed the catalog, and `SyncSetup verify` to verify encrypted round trips and every cover checksum. The desktop uses a separate `private-sync-baseline.json`; the old service's revision history is not reused. In desktop Settings, **Connect iPhone** displays a private QR code generated locally. On iPhone, tap the connection control, select **Scan QR code**, scan the desktop screen and connect. **Copy or show the connection code** on Windows and **Paste code** on iPhone provide a manual fallback. Both devices then sync while open, retaining local edits during outages and requiring review for conflicting edits. Pairing failures identify the failing step without displaying credentials; Keychain failures include a status code to help diagnose signing or device-lock issues.

## Previous hosted copy

The prior Sites service is retired. After verifying the encrypted Cloudflare migration, its 228 live catalog records and 228 cover objects were deleted; both storage counts are now zero and the old application returns HTTP 410. Its desktop credential is disabled and the source deployment integration removed. The Sites connector has no project-delete action, so an empty Site entry and provider-managed version/backup retention may remain until removed through the hosting interface. The Windows catalog and cover files are intact.
