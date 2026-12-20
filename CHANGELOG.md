# Changelog

All notable changes to the Insert Affiliate Unity SDK will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.8.0] - 2026-12-20

### Added
- **Clipboard only matching** - new `insertLinksClipboardOnly` option on `Initialize` (default `false`). On iOS, Insert Links installs are matched only by the ID on the clipboard. The SDK collects and sends no device details, and sends nothing when there is no ID

## [1.7.0] - 2026-12-08

### Changed
- **Insert Links** (universal links, custom-domain https links, the `ia-` scheme and the Android `insertAffiliate` parameter) now ask the backend to validate the short code (`getDeepLinkData`) before storing it, and store the server's code. A not-found, error or rate-limited (429) reply stores nothing. If the server can't be reached or can't confirm the code, the code from the link is stored. A link whose code is already stored is skipped without a lookup
- For codes confirmed from those links, `GetDeepLinkData()` now returns the `getDeepLinkData` response instead of the `checkAffiliateExists` response, and `GetAffiliateId()` returns the server's code. `SetShortCode` and the install referrer still store the `checkAffiliateExists` response
- Install referrer handling is unchanged

## [1.6.0] - 2026-11-26

### Added
- **Refer a friend panel** - follows the dashboard's display settings
  - `ReferralProgramConfig.showCode`: false hides the short code on the panel, which then shows the link alone (true when an older server does not send it). The code still shows when there is no link, since it is then the only thing to share
  - `MyAffiliateDetails.rewardDaysEarned` and `earnedDisplay` (`cash`, `days`): the panel's stats show Referrals, then Earned only when `cash` and a "Days earned" stat only when `days`. Older servers show cash only. New `ReferralStrings`: `DaysEarnedLabel`, `DayUnit` and `DaysUnit` (`{count}` is replaced)

## [1.5.0] - 2026-09-27

### Added
- **In-app referrals** - turn your app's users into affiliates and let them refer friends
  - `CreateAffiliateForUser()`, `VerifyAffiliateCode()` to join or reconnect a user (6-digit email code for existing affiliates)
  - `GetMyAffiliateDetails()` for the user's link, referral counts and earnings
  - `IsUserAnAffiliate()`, `SignOutAffiliate()`, `GetReferralProgramConfig()`
  - `ShareReferralLink()` (system share sheet on iOS and Android) and `GetReferralShareText()`
  - `ShowReferAFriend()` drop-in "Refer a friend" panel built with uGUI, themeable from code or the dashboard
  - Automatic referrer rewards: `ReferrerAccountOptions` (`appUserId`, `playPurchaseToken`) overloads of `CreateAffiliateForUser()` and `VerifyAffiliateCode()`, and `SetReferrerAccount()` for accounts added after joining
  - Enrol and verify send this device's id (the one in the insert affiliate identifier) to block self-referrals
  - Enrol, verify and `SetReferrerAccount()` send the phone's OS (`os`: `ios` or `android`) so the server can pick the referrer's reward store; left out in the editor and on other platforms
  - `MyAffiliateDetails` gains `rewardsGranted`, `premiumUntil` and `rewardCodes`
  - `ReferralRewardCode.store` (`app_store` or `google_play`, missing means `app_store`) with `IsAppStore` / `IsGooglePlay`, and `RewardCodesForPlatform()`: the panel lists App Store codes on iOS, Google Play promo codes on Android and every code elsewhere
  - The panel shows "Free premium until {date}" and a "Your rewards" list of the phone's store codes with a "Redeem" button
  - `ReferAFriendOptions.appUserId` and `playPurchaseToken`: the panel passes them when the user joins or verifies, and saves them once with `SetReferrerAccount()` when it opens for a user who has already joined
  - `ReferAFriendOptions.strings`: a `ReferralStrings` with one optional field per label on the panel, for translation or different wording. A field left null or blank keeps the English default, and `{email}` and `{date}` are replaced wherever the value puts them
- Runtime assembly now references `UnityEngine.UI` (package dependency `com.unity.ugui`)

## [1.4.0] - 2026-05-16

### Added
- **Insert Links** - Built-in deep linking solution, no third-party SDK required
  - iOS: Universal Links, custom URL schemes, clipboard UUID matching, fingerprint detection
  - Android: App Links, Google Play Install Referrer, `?insertAffiliate=` query param
  - Custom domain universal/app link support
  - Deferred deep linking via probabilistic device fingerprint matching
- **Native iOS plugin** for real iOS version detection and clipboard access
- **Native Android plugin** for Google Play Install Referrer capture
- **`insertLinksClipboardEnabled` parameter** in `Initialize()` for clipboard-based attribution
- **`HandleInsertLinks()` method** for routing deep link URLs through Insert Links
- **Country field** sent in detection payload for improved matching accuracy

### Fixed
- Custom URL scheme parsing for new format (`ia-companycode://insert-affiliate?code=SHORTCODE`)
- Universal link parsing for non-V1 format (`insertaffiliate.link/companycode/shortcode`)
- `DateTimeOffset` crash in `GetAffiliateExpiryTimestamp()` when DateTime.Kind is Local

## [1.3.1] - 2026-03-29

### Fixed
- **Offer code sanitization** - Fixed offer codes with dashes/underscores being stripped (e.g. `pro-v3-ext` was incorrectly becoming `prov3ext`)
  - Now checks for API error responses before cleaning the offer code
  - Sanitization regex updated to preserve dashes and underscores

## [1.1.0] - 2025-11-23

### Added
- **New `GetAffiliateDetails()` method** - Retrieve affiliate information without setting the identifier
  - Returns `AffiliateDetailsPublic` object with affiliateName, affiliateShortCode, and deeplinkUrl
  - Useful for displaying affiliate info or showing personalized content based on referrer
  - Automatically strips UUIDs from codes
  - Works with both short codes and deep link URLs

- **New `AffiliateDetailsPublic` class** - Public class for affiliate information
  - Contains affiliateName, affiliateShortCode, and deeplinkUrl properties

### Changed
- **BREAKING: `SetShortCode()` now includes validation callback** - Method signature changed from `void` to include `Action<bool>` callback parameter
  - Validates short codes against the Insert Affiliate API before storing
  - Callback receives `true` if code is valid and stored, `false` otherwise
  - Provides immediate feedback for user-facing validation
  - Callback parameter is optional (defaults to null) for backwards compatibility

### Fixed
- **Offer Code API** - Fixed to properly include company code and platform type in API requests
  - URL now correctly formatted as: `/v1/affiliateReturnOfferCode/{companyCode}/{affiliateLink}?platformType={platformType}`
  - Platform type defaults to "ios", with "android" on Android builds
  - Ensures offer codes are properly retrieved from the API

### Documentation
- Added comprehensive README documentation for `GetAffiliateDetails()`
- Updated `SetShortCode()` documentation with validation examples
- Added Unity code examples showing callback-based validation patterns
- Updated API reference section with new method signatures

## [1.0.0] - 2024-11-21

### Added
- Initial release of Insert Affiliate Unity SDK
- Affiliate tracking and attribution
- Short code support
- Deep linking integration
- Event tracking
- Offer codes / Dynamic Product IDs
- Attribution timeout functionality
- Insert Links support
- App Store Direct Integration (iOS)
- RevenueCat integration support
