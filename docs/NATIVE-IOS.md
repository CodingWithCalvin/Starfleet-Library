# Native iPhone app and private sync

The mobile project targets `net10.0-ios` with Uno's native UIKit renderer. It contains Collection and Wishlist, local file persistence, format ribbons, filters, edition editing and native AVFoundation camera barcode scanning. ISBNs check existing editions before lookup or adding another copy. UPC/EAN codes without an ISBN can be read but require a title/ISBN search to identify the book. Camera frames never leave the device. Camera permission denial, cancellation and app backgrounding stop camera use; manual ISBN entry remains available.

## Azure account sign-in

The community edition uses **Account → Sign in**. Sign in with your library email and password in the system browser, verify the short connection code, approve, and return to the app. Your account's Collection, Wishlist and Buying guide download automatically and remain usable offline. To add books from a spreadsheet, open **Import collection** in the website. See [spreadsheet imports](COMMUNITY-LIBRARY.md#importing-an-existing-collection) and [native sign-in](COMMUNITY-LIBRARY.md#signing-in-on-iphone).

The original paired library remains available through **Account → Open original paired library**. The Cloudflare service below supports that original mode. Signing in to an Azure account does not import or delete the paired library.

## GitHub-hosted Mac builds

`.github/workflows/ios.yml` builds on GitHub's `macos-26` runners, with Xcode 26.6 and the .NET 10.0.302.1 iOS workload set pinned together. Pushes to main build a Release/AOT simulator application, with LLVM optimization disabled only for simulator builds to shorten CI compilation. The simulator bundle uses local ad-hoc code signing and verifies its signature; no Apple account or provisioning profile is needed for this. The workflow allows time for the simulator's first boot, installs and launches the app, checks that its process stays running, and captures a screenshot. The application ZIP is uploaded before the launch check so it remains available if simulator startup fails; screenshots and startup diagnostics are separate artifacts. The application artifact is for a Mac simulator, not installation on an iPhone. Signed device builds retain the default Release optimization.

An Apple Developer membership is required for TestFlight distribution. Once enrolled, register `com.calvin.starfleetlibrary.mobile`, create the distribution certificate/profile and add these GitHub Actions secrets: `IOS_CERTIFICATE_P12_BASE64`, `IOS_CERTIFICATE_PASSWORD`, `IOS_PROVISION_PROFILE_BASE64`, `IOS_KEYCHAIN_PASSWORD`, `IOS_SIGNING_IDENTITY`, and `IOS_PROFILE_NAME`. Run the workflow with `signed=true` to produce an IPA for TestFlight upload. No signing material belongs in source control. The workflow currently produces the signed artifact; automatic App Store Connect upload can be configured after enrollment.

If GitHub cannot allocate an ARM Mac runner, start either iPhone workflow manually and choose **runner → macos-26-intel**. It uses the same pinned Xcode and iOS workload. Simulator builds and tests use the selected Mac's architecture; when reusing a `simulator_run` artifact, select the same runner architecture that built it. Device IPAs always target ARM64 iPhones regardless of the build Mac.

## Sideload on your iPhone from Windows

The **iPhone sideload IPA** workflow (`.github/workflows/ios-sideload.yml`) runs on relevant pushes to main and can also be started with **Actions → iPhone sideload IPA → Run workflow**. It uses the same hosted Mac toolchain to publish a Release/AOT **ios-arm64** device build. LLVM optimization is disabled for faster personal-test builds. Apple signing and provisioning are deferred to Sideloadly on your PC; this workflow needs no Apple account or signing secrets.

CI checks the IPA's ZIP integrity, Payload structure, bundle identifier, iPhoneOS manifest, and ARM64 executable's iOS platform. A successful build uploads **Starfleet-Library-iPhone-Sideload** for 30 days. The artifact contains `StarfleetLibrary-Sideload.ipa` and its SHA-256 checksum. This verifies the package, not installation, camera scanning, or private sync on a physical phone.

1. Download **Starfleet-Library-iPhone-Sideload** from a successful workflow run and extract the downloaded ZIP. Use the `.ipa` inside it, not the simulator ZIP from **Native iPhone**.
2. Install [Sideloadly](https://sideloadly.io/) for Windows and the Apple prerequisites linked on its official download page.
3. Connect the iPhone by USB, unlock it, and accept **Trust This Computer**.
4. Select `StarfleetLibrary-Sideload.ipa` in Sideloadly, select your phone, and sign in with your Apple account there. Start installation. Apple credentials are entered locally in Sideloadly, not in this repository or GitHub Actions.
5. Follow the phone's trust prompts. On iOS 16 or later, enable **Settings → Privacy & Security → Developer Mode** and restart when prompted. If needed, trust your developer identity under **Settings → General → VPN & Device Management**.
6. Open Starfleet Library and choose **Account → Sign in**. Use the same library account as on the website, compare the short connection code, and approve the device. Your collection and wishlist will download.

Free-account apps need refreshing every **7 days**, with a limit of **3 sideloaded apps**. Sideloadly can refresh automatically when the PC is running and the phone is reachable over USB or configured Wi-Fi. For updates and refreshes, keep the same Apple account and bundle identifier and install over the existing app to preserve its local data. See [Sideloadly's setup and refresh FAQ](https://sideloadly.io/faq).

## Existing paired libraries

On iPhone, **Account → Open original paired library** opens your original device library. If you already have a Cloudflare recovery code, use the connection control to scan or paste it. The iPhone keeps the key in its device-only Keychain. Keep the recovery code private. The website’s **Import collection** page lets you add copies to your community account using an Excel workbook.

For an existing Cloudflare deployment, see the [Worker configuration instructions](../README.md#fork-and-use-your-own-cloudflare-account). The legacy Worker offers an encrypted single-library sync service and its own browser reader.
