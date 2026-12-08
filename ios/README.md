# Starfleet Library for iPhone

The SwiftUI app runs on iOS 17 and later and uses `com.starfleetlibrary.ios`. Sign in with the same email and password you use at starfleetlibrary.app. The app reads and writes to the same library service.

## Install on an iPhone

1. Open a successful **Native iPhone** workflow run and download **StarfleetLibrary-Swift-iPhone** under **Artifacts**. Extract the ZIP to get `StarfleetLibrary-Swift-iPhone.ipa`. [iPhone builds](https://github.com/CodingWithCalvin/Starfleet-Library/actions/workflows/ios.yml)
2. On Windows, connect and unlock your iPhone, open Sideloadly, select the IPA and sign it with your Apple ID. The downloaded IPA needs signing before iOS can launch it.
3. Follow the device prompts to trust your developer profile and enable Developer Mode if required by iOS. Open **Starfleet Library** and sign in.

For verification and password recovery, the email link opens the website. You can also copy the link into the app’s account screen to complete the flow there.

## Browse and contribute

Use **Collection**, **Book Catalog**, **Scan** and **Buying Guide** in the tab bar. **More** contains the wishlist, imports, friends and sharing, profile, submissions and reviews. Administration appears for accounts with the corresponding permissions. The collection and catalog each remember their layout. To scan, tap the barcode in the camera view, check the digits and choose **Use barcode**. The optional comic add-on distinguishes issues that share a retail code.

## Build and test

Open `ios/StarfleetLibrary.xcodeproj` in Xcode 16 or later. Select the **StarfleetLibrary** scheme and an iPhone simulator. To install a development build from Xcode, select your signing team for the app target.

On a Mac with an iPhone simulator, .NET 10 and `jq` installed, run the following from the repository root. The script creates a disposable SQLite library, runs the Swift unit and interface tests against it, and stops the fixture server. The release app uses the production HTTPS service.

```sh
bash ios/test-simulator.sh
```

The Xcode project bundles the same story-arc and numbered-book reference files as the website. Native thumbnail decoding, in-memory image caching and lazily created shelf rows keep cover browsing responsive.
