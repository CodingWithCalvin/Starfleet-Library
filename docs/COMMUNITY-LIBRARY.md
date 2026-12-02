# Accounts and community catalog

Starfleet Library is a web app for managing Star Trek books and comics on your phone, tablet or computer. Your account holds your collection, wishlist and private reading history. [Open Starfleet Library](https://starfleetlibrary.app/)

## Signing in on iPhone

1. Open Starfleet Library in Safari. For a Home Screen icon, open **Share**, choose **Add to Home Screen**, turn on **Open as Web App** and tap **Add**. Depending on your Safari layout, **Share** may be under the page menu. [Apple’s Home Screen instructions](https://support.apple.com/en-hk/guide/iphone/iphea86e5236/27/ios/27)
2. Open the Home Screen icon or continue in Safari. Choose **Sign in** and use the email and password from your existing Starfleet Library account. **Collection** and **Wishlist** show the copies saved to that account.
3. In a bookstore, open **Buying guide** to see what’s missing, or tap **Scan barcode** to check a book. Both use the online catalog. [Scanning while shopping](#scanning-while-shopping)

## Accounts and collections

Choose **Create an account** and enter an email address. Open the verification email to choose a password. To recover your account, choose **Sign in → Forgot password?** and enter your library email. The reset link works once and expires after 30 minutes. Saving the new password signs you out on every device. Sign in again with the new password to open your library.

Open your name in the upper-right corner and choose **Profile** to edit your display name, bio, location and favorite Star Trek series. You can use initials, upload a profile picture, or import your Gravatar using your account email. Choosing Gravatar sends a hash of your email to Gravatar to retrieve the image.

Your **Collection** shows your profile above your books. In **Profile**, choose which details appear when someone visits your shared collection. Your picture, bio, location and favorite series each have a separate checkbox, all off by default. Your display name also appears on your catalog contributions.

The appearance setting in **Profile** lets you choose System, Light or Dark for this browser. **Sign Out** is in the menu under your name.

Each copy in your library references a catalog edition. Add an edition more than once to track duplicate copies, and add each format you own separately. Your ownership, reading progress, rating and notes belong to each copy. **Profile → Export my library** downloads your library data.

To permanently close your account, open the danger section at the bottom of **Profile**, enter your current password and type `DELETE`. Deletion signs you out on every device and removes your profile, collection, wishlist and sharing links. Book definitions you contributed remain in the shared catalog, with their history attributed to “Deleted member.” Other readers keep their copies.

## Catalog submissions and corrections

The catalog covers officially licensed Star Trek publications, including novels, comics, reference books, technical manuals and guides. Everyone can browse approved definitions, covers and revision history. Members can submit new editions and corrections.

1. Choose **Submit a book**, or open an approved edition and choose **Propose correction**. An ISBN lookup can fill in draft metadata. Check the title, authors, format and cover against the edition.
2. Provide a publisher or license-holder reference showing the publication is eligible. Use the publisher or issue identifier for publications without an ISBN.
3. Submit the definition and follow it in **My submissions**. Three other members can approve the same revision, or an administrator can verify and publish it directly. Replacing a pending proposal starts a new review.
4. After approval, members can add the edition to Collection or Wishlist. Approved corrections also appear in every collection using that edition. Each member keeps their own copies and reading records.

Editions of the same story can share a work identifier. This groups formats together in cover view while preserving each edition’s publication details.

## Administration

To publish a book you submitted as an administrator or owner, open the pending revision in **My submissions**. Review the edition metadata and the publisher or license-holder evidence, choose **Approve as administrator**, confirm both checks and record a reason. The edition is available immediately to add to Collection or Wishlist. The same action works for corrections. Revision history identifies administrator approvals, and the administration audit records who made the decision and why.

In **Administration → Book definitions**, open an approved edition and choose **Propose correction**. Administrators can also withdraw or restore an edition with a recorded reason. A withdrawn definition becomes unavailable for new additions. Existing owners retain their personal records.

**Administration → Reports** shows reports awaiting review, oldest first. The tab shows the open count. Inspect the reported edition or submission, then choose **Resolve report** to record the outcome and remove it from the queue.

**Administration → Members** lists accounts, roles and access status. Owners can also search by email. To appoint an administrator or suspend an account, choose **Manage**, update access, enter a reason and save. To delete an ordinary member, the owner must confirm the account and give a reason. Deletion removes the member’s private library and pending votes. Shared editions and completed reviews retain anonymous attribution. Set up the first owner using the database administration tool. [Azure deployment and owner setup](../infra/azure/README.md#database-and-first-owner)

## Friends and public collections

Open **Friends** in the navigation or choose **Share collection** from Collection. Give someone your friend code or enter theirs and choose **Send friend request**. Once the recipient accepts, both members can view each other’s owned books, covers, formats and copy counts. Either person can remove the friendship.

Choose **Make collection public** for a read-only link that anyone can open. To make the address easier to remember, choose a **Public handle**, such as `excelsior`, and save it. Your link will look like `/u/excelsior`. Your existing generated link also works while sharing is on. Turning sharing off disables both addresses and reserves the handle for you. Turning it back on restores your named address and generates a fresh random link.

Paste either public link into a messaging or social app that supports link previews. The preview shows your display name, the number of distinct editions on your public shelf, and up to three book covers. A shelf without cover artwork uses the Starfleet Library emblem. Turning off public sharing stops new preview requests. Some apps keep their own copy of a preview they already fetched.

When you visit another member’s public collection, choose **Add friend** to send them a request. Guests can sign in from the shelf and then choose whether to send the request. The recipient can accept in **Friends** or on the sender’s public shelf. For a private collection, exchange friend codes.

Visitors see your display name, owned editions and the profile details you choose to share. These choices apply to both accepted friends and visitors to a public collection. Use **Friends** to control who can open the collection. Wishlists, notes, ratings and reading progress stay private.

To share a cover, link to the book’s catalog page or a public collection. Cover images display within Starfleet Library. Direct image links and embeds on other websites are blocked.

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

On **Review submissions → Spreadsheet validation**, members can check the supplied book information, prepare a definition, and provide a publisher or license-holder link explaining its eligibility. A new definition can be published through community or administrator approval. An administrator can also match an approved edition or decline an entry with a reason. The uploader sees that reason beside **Declined** in their import history. Reviewers see bibliographic details. Personal notes and shelf choices stay private.
