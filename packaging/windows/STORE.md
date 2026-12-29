# Publishing in the Microsoft Store

Microsoft signs apps from the Store, so Windows shows no "unknown publisher" warning for them. No certificate is needed, and an account is free.

## 1. Create the account

1. Go to [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com) and choose **Get started for free**. Start there: other ways in lead to the old sign-up.
2. Choose **Individual developer**. Microsoft asks for a company account if you publish as part of a business or profession.
3. Sign in with a Microsoft account, then verify your identity with a government ID and a selfie.
4. Pick a publisher name. Everyone sees it in the Store.

## 2. Reserve the name

In [Partner Center](https://partner.microsoft.com/dashboard), open **Apps & Games**, choose **New product > MSIX or PWA app** and reserve *OLED Look*. If the name is taken, try *OLED Look for LCD*. A reserved name is held for three months.

## 3. Put your product identity in the package

Open **Product identity** and copy three values into the defaults at the top of [`msix.ps1`](msix.ps1). They aren't secret.

| Partner Center | `msix.ps1` |
| --- | --- |
| Package/Identity/Name | `$Name` |
| Package/Identity/Publisher | `$Publisher` |
| Package/Properties/PublisherDisplayName | `$PublisherName` |

If you reserved a different name, change both `DisplayName` values in the same file too.

Push the change. When the *Build* run on GitHub is done, download `microsoft-store` from the bottom of its page and unzip it. The `.msix` inside is the package. Packages from before this change don't have your identity, and the Store refuses them.

## 4. Fill in the submission

Choose **Start your submission** and go through the pages. Every answer is in [`store-listing.md`](store-listing.md), ready to copy. Upload the `.msix` on the **Packages** page.

## 5. Submit

Choose **Submit for certification**. Microsoft emails you the result. If something is refused, the report says why.

## Later versions

Raise `VERSION`, push, and upload the new `.msix` in a new submission. The Store updates everyone who installed the app from there. The Store copy doesn't use GitHub for updates, and starts at sign-in through the package.
