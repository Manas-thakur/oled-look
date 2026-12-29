# Publishing in the Microsoft Store

Apps from the Store are signed by Microsoft, so Windows shows no "unknown publisher" warning. The Store signs the package itself; no certificate is needed.

1. Create a developer account at [Partner Center](https://partner.microsoft.com/dashboard) and verify your identity.
2. Choose **New product > MSIX or PWA app** and reserve the name *OLED Look*.
3. Open **Product identity** and copy the three values into the defaults at the top of [`msix.ps1`](msix.ps1): `Package/Identity/Name`, `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName`.
4. Push. The *Build* run on GitHub has a `microsoft-store` file with the finished `.msix`.
5. Upload it in Partner Center. Use [`docs/screenshot.png`](../../docs/screenshot.png) as the screenshot and [`PRIVACY.md`](../../PRIVACY.md) as the privacy policy address.
6. Partner Center asks why the app needs `runFullTrust`: *It is a desktop app that changes the display's color curve with SetDeviceGammaRamp and the Magnification API, which need full trust.*

The Store copy leaves updates to the Store, and starts at sign-in through the package.
