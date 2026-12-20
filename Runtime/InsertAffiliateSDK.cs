using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Networking;

namespace InsertAffiliate
{
    /// <summary>
    /// Insert Affiliate SDK for Unity
    /// Provides affiliate tracking, deep linking, and attribution functionality
    /// </summary>
    public static partial class InsertAffiliateSDK
    {
        // SDK Configuration
        private static string companyCode;
        private static bool isInitialized = false;
        private static bool verboseLogging = false;
        private static bool insertLinksEnabled = false;
        private static bool insertLinksClipboardEnabled = false;
        private static bool insertLinksClipboardOnly = false;
        private static float? affiliateAttributionActiveTime = null;
        private static bool preventAffiliateTransfer = false;

        // Storage Keys
        private const string KEY_SHORT_UNIQUE_DEVICE_ID = "InsertAffiliate_ShortUniqueDeviceID";
        private const string KEY_INSERT_AFFILIATE_IDENTIFIER = "InsertAffiliate_Identifier";
        private const string KEY_AFFILIATE_STORED_DATE = "InsertAffiliate_StoredDate";
        private const string KEY_OFFER_CODE = "InsertAffiliate_OfferCode";
        private const string KEY_APP_ACCOUNT_TOKEN = "InsertAffiliate_AppAccountToken";
        private const string KEY_AFFILIATE_EMAIL = "InsertAffiliate_AffiliateEmail";
        private const string KEY_AFFILIATE_ID = "InsertAffiliate_AffiliateId";
        private const string KEY_COMPANY_NAME = "InsertAffiliate_CompanyName";
        private const string KEY_DEEP_LINK_DATA = "InsertAffiliate_DeepLinkData";
        private const string KEY_SDK_INIT_REPORTED = "InsertAffiliate_SdkInitReported";
        private const string KEY_REPORTED_AFFILIATE_ASSOCIATIONS = "InsertAffiliate_ReportedAssociations";
        private const string KEY_SYSTEM_INFO_SENT = "InsertAffiliate_SystemInfoSent";

#if UNITY_IOS
        [DllImport("__Internal")]
        private static extern string _InsertAffiliate_GetIOSVersion();
        [DllImport("__Internal")]
        private static extern string _InsertAffiliate_GetClipboardString();
#endif

        private static string GetNativeOSVersion()
        {
#if UNITY_IOS
            try
            {
                string nativeVersion = _InsertAffiliate_GetIOSVersion();
                if (verboseLogging) Debug.Log($"[Insert Affiliate] Native iOS version: {nativeVersion}");
                if (!string.IsNullOrEmpty(nativeVersion)) return nativeVersion;
            }
            catch (System.Exception e)
            {
                if (verboseLogging) Debug.Log($"[Insert Affiliate] Native version call failed: {e.GetType().Name}: {e.Message}");
            }
#endif
            string os = SystemInfo.operatingSystem;
            if (verboseLogging) Debug.Log($"[Insert Affiliate] Fallback OS string: {os}");
            var m = System.Text.RegularExpressions.Regex.Match(os, @"[\d]+\.[\d]+\.?[\d]*");
            return m.Success ? m.Value : os;
        }

        private static string GetClipboardUUID()
        {
            if (!insertLinksClipboardEnabled) return null;

            if (!string.IsNullOrEmpty(Application.absoluteURL))
            {
                if (verboseLogging) Debug.Log("[Insert Affiliate] App opened via deep link, skipping clipboard check");
                return null;
            }

#if UNITY_IOS
            try
            {
                string clipboard = _InsertAffiliate_GetClipboardString();
                if (string.IsNullOrEmpty(clipboard)) return null;

                clipboard = clipboard.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(clipboard,
                    @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$"))
                {
                    if (verboseLogging) Debug.Log($"[Insert Affiliate] Valid clipboard UUID found: {clipboard}");
                    return clipboard;
                }

                if (verboseLogging) Debug.Log("[Insert Affiliate] Clipboard content is not a valid UUID");
            }
            catch (System.Exception e)
            {
                if (verboseLogging) Debug.Log($"[Insert Affiliate] Clipboard access failed: {e.Message}");
            }
#endif
            return null;
        }

        public enum AffiliateAssociationSource
        {
            DeepLinkIos,       // iOS custom URL scheme (ia-companycode://shortcode)
            DeepLinkAndroid,   // Android deep link with ?insertAffiliate= param
            UniversalLink,     // Universal/App link
            ShortCodeManual,   // Developer called SetShortCode()
            ReferringLink,     // Developer called SetInsertAffiliateIdentifier()
            InsertLinksMatch   // Backend fingerprint match from Insert Links detection
        }

        private static string SourceToString(AffiliateAssociationSource source)
        {
            switch (source)
            {
                case AffiliateAssociationSource.DeepLinkIos:
                    return "deep_link_ios";
                case AffiliateAssociationSource.DeepLinkAndroid:
                    return "deep_link_android";
                case AffiliateAssociationSource.UniversalLink:
                    return "universal_link";
                case AffiliateAssociationSource.ShortCodeManual:
                    return "short_code_manual";
                case AffiliateAssociationSource.ReferringLink:
                    return "referring_link";
                case AffiliateAssociationSource.InsertLinksMatch:
                    return "clipboard_match";
                default:
                    return "unknown";
            }
        }

        // Override token for testing
        private static string overrideAppAccountToken = null;

        // API Endpoints
        private const string API_BASE_URL = "https://api.insertaffiliate.com";
        private const string API_CONVERT_LINK = "/V1/convert-deep-link-to-short-link";
        private const string API_OFFER_CODE = "/v1/affiliateReturnOfferCode";
        private const string API_TRACK_EVENT = "/v1/trackEvent";
        private const string API_EXPECTED_TRANSACTION = "/v1/api/app-store-webhook/create-expected-transaction";
        private const string API_CHECK_AFFILIATE = "/V1/checkAffiliateExists";
        private const string LINK_BASE_URL = "https://insertaffiliate.link";
        private const string API_GET_DEEP_LINK_DATA = "/V1/getDeepLinkData";
        private const string API_SDK_INIT = "/V1/onboarding/sdk-init";
        private const string API_AFFILIATE_ASSOCIATED = "/V1/onboarding/affiliate-associated";

        // Events
        public static event Action<string, string> OnAffiliateIdentifierChanged;

        // Callback
        private static Action<string, string> insertAffiliateIdentifierChangeCallback;

        /// <summary>
        /// Initialize the Insert Affiliate SDK
        /// </summary>
        /// <param name="companyCode">Your Insert Affiliate company code</param>
        /// <param name="verboseLogging">Enable verbose logging for debugging</param>
        /// <param name="insertLinksEnabled">Enable Insert Links deep linking</param>
        /// <param name="affiliateAttributionActiveTime">Optional attribution timeout in seconds</param>
        /// <param name="preventAffiliateTransfer">If true, prevents overwriting an existing affiliate with a new one</param>
        /// <param name="insertLinksClipboardOnly">If true, matches iOS installs by the clipboard ID only and sends no device details</param>
        public static void Initialize(
            string companyCode,
            bool verboseLogging = false,
            bool insertLinksEnabled = false,
            bool insertLinksClipboardEnabled = false,
            float? affiliateAttributionActiveTime = null,
            bool preventAffiliateTransfer = false,
            bool insertLinksClipboardOnly = false)
        {
            if (isInitialized)
            {
                Debug.LogWarning("[Insert Affiliate] SDK is already initialized");
                return;
            }

            if (string.IsNullOrEmpty(companyCode))
            {
                Debug.LogError("[Insert Affiliate] Company code cannot be empty");
                return;
            }

            InsertAffiliateSDK.companyCode = companyCode;
            InsertAffiliateSDK.verboseLogging = verboseLogging;
            InsertAffiliateSDK.insertLinksEnabled = insertLinksEnabled;
            InsertAffiliateSDK.insertLinksClipboardEnabled = insertLinksClipboardEnabled || insertLinksClipboardOnly;
            InsertAffiliateSDK.insertLinksClipboardOnly = insertLinksClipboardOnly;
            InsertAffiliateSDK.affiliateAttributionActiveTime = affiliateAttributionActiveTime;
            InsertAffiliateSDK.preventAffiliateTransfer = preventAffiliateTransfer;

            isInitialized = true;

            // Ensure we have a unique device ID
            GetOrCreateShortUniqueDeviceID();

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] SDK initialized with company code: {companyCode}");
                Debug.Log($"[Insert Affiliate] Verbose logging: {verboseLogging}");
                Debug.Log($"[Insert Affiliate] Insert Links enabled: {insertLinksEnabled}");
                Debug.Log($"[Insert Affiliate] Attribution timeout: {(affiliateAttributionActiveTime.HasValue ? $"{affiliateAttributionActiveTime.Value}s" : "None")}");
                Debug.Log($"[Insert Affiliate] Prevent affiliate transfer: {preventAffiliateTransfer}");
            }

            ReportSdkInitIfNeeded();

            if (insertLinksEnabled)
            {
                SendInsertLinksDetectionIfNeeded();
                CaptureInstallReferrerIfNeeded();
            }
        }


        /// <summary>
        /// Reports SDK initialization to the backend for onboarding verification.
        /// Only reports once per install to minimize server load.
        /// </summary>
        private static void CaptureInstallReferrerIfNeeded()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (PlayerPrefs.GetInt("InsertAffiliate_ReferrerCaptured", 0) == 1) return;

            try
            {
                using (var pluginClass = new AndroidJavaClass("com.insertaffiliate.unity.InsertAffiliateInstallReferrer"))
                {
                    pluginClass.CallStatic("getInstallReferrer");
                }
                if (verboseLogging) Debug.Log("[Insert Affiliate] Install referrer capture initiated");
            }
            catch (System.Exception e)
            {
                if (verboseLogging) Debug.Log($"[Insert Affiliate] Install referrer capture failed: {e.Message}");
            }
#endif
        }

        public static void ProcessInstallReferrer(string referrer)
        {
            if (string.IsNullOrEmpty(referrer))
            {
                if (verboseLogging) Debug.Log("[Insert Affiliate] Install referrer is empty");
                return;
            }

            if (verboseLogging) Debug.Log($"[Insert Affiliate] Install referrer received: {referrer}");

            PlayerPrefs.SetInt("InsertAffiliate_ReferrerCaptured", 1);
            PlayerPrefs.Save();

            string[] pairs = referrer.Split('&');
            foreach (string pair in pairs)
            {
                string[] kv = pair.Split('=');
                if (kv.Length == 2 && kv[0] == "insertAffiliate")
                {
                    string shortCode = kv[1].Trim().ToUpper();
                    if (!string.IsNullOrEmpty(shortCode))
                    {
                        if (verboseLogging) Debug.Log($"[Insert Affiliate] Install referrer short code: {shortCode}");
                        FetchDeepLinkData(shortCode, AffiliateAssociationSource.DeepLinkAndroid);
                    }
                    return;
                }
            }

            if (verboseLogging) Debug.Log("[Insert Affiliate] No insertAffiliate parameter in referrer");
        }

        private static void ReportSdkInitIfNeeded()
        {
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(ReportSdkInitCoroutine());
        }

        private static IEnumerator ReportSdkInitCoroutine()
        {
            // Only report once per install
            if (PlayerPrefs.GetInt(KEY_SDK_INIT_REPORTED, 0) == 1)
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] SDK initialization already reported, skipping");
                }
                yield break;
            }

            if (verboseLogging)
            {
                Debug.Log("[Insert Affiliate] Reporting SDK initialization for onboarding verification...");
            }

            var payload = new SdkInitPayload { companyId = companyCode };
            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            string url = $"{API_BASE_URL}{API_SDK_INIT}";

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    PlayerPrefs.SetInt(KEY_SDK_INIT_REPORTED, 1);
                    PlayerPrefs.Save();

                    if (verboseLogging)
                    {
                        Debug.Log("[Insert Affiliate] SDK initialization reported successfully");
                    }
                }
                else if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] SDK initialization report failed with status: {request.responseCode}");
                }
            }
        }

        /// <summary>
        /// Reports a new affiliate association to the backend for tracking.
        /// Only reports each unique affiliateIdentifier once to prevent duplicates.
        /// </summary>
        private static void SendInsertLinksDetectionIfNeeded()
        {
            if (PlayerPrefs.GetInt(KEY_SYSTEM_INFO_SENT, 0) == 1)
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] Insert Links detection already sent, skipping");
                }
                return;
            }

            if (insertLinksClipboardOnly)
            {
                SendClipboardId();
                return;
            }

            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(SendInsertLinksDetectionCoroutine());
        }

        /// <summary>
        /// Sends the clipboard ID with no device details, and nothing at all when there isn't one.
        /// </summary>
        private static void SendClipboardId()
        {
            string clipboardId = GetClipboardUUID();
            if (string.IsNullOrEmpty(clipboardId))
            {
                // Marked as done so the paste prompt doesn't come back on every launch
                PlayerPrefs.SetInt(KEY_SYSTEM_INFO_SENT, 1);
                PlayerPrefs.Save();
                if (verboseLogging) Debug.Log("[Insert Affiliate] Clipboard only: no click ID on the clipboard, nothing sent");
                return;
            }

            string payload = JsonUtility.ToJson(new ClipboardOnlyPayload { clipboardID = clipboardId });
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(PostInsertLinksDetection(payload));
        }

        // Separate from InsertLinksDetectionPayload because JsonUtility writes every field, even empty ones
        [System.Serializable]
        private class ClipboardOnlyPayload
        {
            public string clipboardID;
        }

        [System.Serializable]
        private class InsertLinksDetectionPayload
        {
            public string systemName;
            public string systemVersion;
            public string model;
            public string localizedModel;
            public bool isPhysicalDevice;
            public string bundleId;
            public string deviceType;
            public string requestTime;
            public long requestTimestamp;
            public string userAgent;
            public int screenWidth;
            public int screenHeight;
            public int screenAvailWidth;
            public int screenAvailHeight;
            public float devicePixelRatio;
            public int screenColorDepth;
            public int screenPixelDepth;
            public int maxTouchPoints;
            public string platform;
            public string os;
            public string osVersion;
            public string browserVersion;
            public string timezone;
            public string language;
            public string country;
            public string clipboardID;
        }

        [System.Serializable]
        private class InsertLinksDetectionResponse
        {
            public bool matchFound;
            public string matched_affiliate_shortCode;
        }

        private static IEnumerator SendInsertLinksDetectionCoroutine()
        {
            if (verboseLogging)
            {
                Debug.Log("[Insert Affiliate] Collecting system info for Insert Links detection...");
            }

            var payload = new InsertLinksDetectionPayload();

#if UNITY_IOS
            payload.systemName = "iOS";
            payload.platform = "iOS";
            payload.os = "iOS";
            payload.deviceType = "mobile";
#elif UNITY_ANDROID
            payload.systemName = "Android";
            payload.platform = "Android";
            payload.os = "Android";
            payload.deviceType = "mobile";
#else
            payload.systemName = SystemInfo.operatingSystem;
            payload.platform = Application.platform.ToString();
            payload.os = SystemInfo.operatingSystem;
            payload.deviceType = "unknown";
#endif

            string osVersionClean = GetNativeOSVersion();

            payload.systemVersion = osVersionClean;
            payload.model = SystemInfo.deviceModel;
            payload.localizedModel = SystemInfo.deviceModel;
            payload.isPhysicalDevice = !Application.isEditor;
            payload.bundleId = Application.identifier;
            payload.osVersion = osVersionClean;
            payload.browserVersion = osVersionClean;

            var now = System.DateTimeOffset.UtcNow;
            payload.requestTime = now.ToString("o");
            payload.requestTimestamp = now.ToUnixTimeMilliseconds();

            payload.userAgent = $"{SystemInfo.deviceModel}; {payload.systemName} {osVersionClean}";

            payload.screenWidth = Screen.width;
            payload.screenHeight = Screen.height;
            payload.screenAvailWidth = Screen.width;
            payload.screenAvailHeight = Screen.height;
            payload.devicePixelRatio = Screen.dpi / 160f;
            payload.screenColorDepth = 24;
            payload.screenPixelDepth = 24;
            payload.maxTouchPoints = 5;

            try
            {
                var tz = System.TimeZoneInfo.Local;
                payload.timezone = tz.StandardName == "Local" ? tz.BaseUtcOffset.ToString() : tz.Id;
            }
            catch
            {
                payload.timezone = "Unknown";
            }

            try
            {
                string locale = System.Globalization.CultureInfo.CurrentCulture.Name;
                payload.language = locale;
                string[] parts = locale.Split('-');
                if (parts.Length >= 2)
                    payload.country = parts[parts.Length - 1];
            }
            catch
            {
                payload.language = "en";
            }

            string clipboardUUID = GetClipboardUUID();
            if (!string.IsNullOrEmpty(clipboardUUID))
            {
                payload.clipboardID = clipboardUUID;
            }

            yield return PostInsertLinksDetection(JsonUtility.ToJson(payload));
        }

        private static IEnumerator PostInsertLinksDetection(string jsonPayload)
        {
            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Insert Links detection payload: {jsonPayload}");
            }

            string url = "https://insertaffiliate.link/V1/appDeepLinkEvents";

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(jsonPayload));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    PlayerPrefs.SetInt(KEY_SYSTEM_INFO_SENT, 1);
                    PlayerPrefs.Save();

                    string responseText = request.downloadHandler.text;

                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Insert Links detection response: {responseText}");
                    }

                    try
                    {
                        var response = JsonUtility.FromJson<InsertLinksDetectionResponse>(responseText);
                        if (response != null && response.matchFound && !string.IsNullOrEmpty(response.matched_affiliate_shortCode))
                        {
                            if (verboseLogging)
                            {
                                Debug.Log($"[Insert Affiliate] Insert Links match found: {response.matched_affiliate_shortCode}");
                            }

                            StoreInsertAffiliateIdentifier(response.matched_affiliate_shortCode, AffiliateAssociationSource.InsertLinksMatch);
                            FetchOfferCode(response.matched_affiliate_shortCode);
                        }
                    }
                    catch (System.Exception e)
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Error parsing detection response: {e.Message}");
                        }
                    }
                }
                else
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Insert Links detection failed: {request.responseCode}");
                    }
                }
            }
        }

        private static void ReportAffiliateAssociationIfNeeded(string affiliateIdentifier, AffiliateAssociationSource source)
        {
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(ReportAffiliateAssociationCoroutine(affiliateIdentifier, source));
        }

        private static IEnumerator ReportAffiliateAssociationCoroutine(string affiliateIdentifier, AffiliateAssociationSource source)
        {
            if (string.IsNullOrEmpty(companyCode))
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] Cannot report affiliate association: no company code available");
                }
                yield break;
            }

            // Get the set of already-reported affiliate identifiers
            string reportedAssociationsJson = PlayerPrefs.GetString(KEY_REPORTED_AFFILIATE_ASSOCIATIONS, "[]");
            List<string> reportedAssociations = new List<string>();
            try
            {
                // Simple JSON array parsing
                string trimmed = reportedAssociationsJson.Trim('[', ']');
                if (!string.IsNullOrEmpty(trimmed))
                {
                    string[] items = trimmed.Split(',');
                    foreach (string item in items)
                    {
                        string clean = item.Trim().Trim('"');
                        if (!string.IsNullOrEmpty(clean))
                        {
                            reportedAssociations.Add(clean);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Error parsing reported associations: {e.Message}");
                }
            }

            // Check if this affiliate identifier has already been reported
            if (reportedAssociations.Contains(affiliateIdentifier))
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Affiliate association already reported for: {affiliateIdentifier}, skipping");
                }
                yield break;
            }

            string sourceString = SourceToString(source);
            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Reporting new affiliate association: {affiliateIdentifier} (source: {sourceString})");
            }

            var payload = new AffiliateAssociationPayload
            {
                companyId = companyCode,
                affiliateIdentifier = affiliateIdentifier,
                source = sourceString,
                timestamp = DateTime.UtcNow.ToString("o")
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            string url = $"{API_BASE_URL}{API_AFFILIATE_ASSOCIATED}";

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    // Add to reported set and persist
                    reportedAssociations.Add(affiliateIdentifier);

                    // Build JSON array string
                    string newJson = "[";
                    for (int i = 0; i < reportedAssociations.Count; i++)
                    {
                        if (i > 0) newJson += ",";
                        newJson += "\"" + reportedAssociations[i] + "\"";
                    }
                    newJson += "]";

                    PlayerPrefs.SetString(KEY_REPORTED_AFFILIATE_ASSOCIATIONS, newJson);
                    PlayerPrefs.Save();

                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Affiliate association reported successfully for: {affiliateIdentifier}");
                    }
                }
                else if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Affiliate association report failed with status: {request.responseCode}");
                }
            }
        }

        /// <summary>
        /// Check if the SDK is initialized
        /// </summary>
        public static bool IsInitialized()
        {
            return isInitialized;
        }

        /// <summary>
        /// Set a callback to be invoked when the affiliate identifier changes
        /// This is useful for updating your IAP provider attribution dynamically
        /// When callback is set, it immediately fires with current identifier/offerCode (if any)
        /// </summary>
        /// <param name="callback">Callback that receives the new affiliate identifier and offer code</param>
        public static void SetInsertAffiliateIdentifierChangeCallback(Action<string, string> callback)
        {
            insertAffiliateIdentifierChangeCallback = callback;

            if (verboseLogging)
            {
                Debug.Log("[Insert Affiliate] Affiliate identifier change callback registered");
            }

            // Immediately fire callback with current values (if callback is not null)
            // This ensures callbacks registered after initialization still receive current state
            if (callback != null)
            {
                string currentIdentifier = ReturnInsertAffiliateIdentifier();
                string currentOfferCode = string.IsNullOrEmpty(OfferCode) ? null : OfferCode;

                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Calling callback immediately with current identifier: {currentIdentifier}, offerCode: {currentOfferCode}");
                }

                callback(currentIdentifier, currentOfferCode);
            }
        }

        /// <summary>
        /// Get or create a user account token and store expected transaction for App Store Direct Integration
        /// This method is for iOS apps using StoreKit 2 without a receipt verification platform
        /// </summary>
        /// <param name="callback">Callback receives the UUID string to use as appAccountToken, or null on error</param>
        /// <param name="overrideUUID">Optional: Override UUID for testing purposes</param>
        public static void ReturnUserAccountTokenAndStoreExpectedTransaction(
            Action<string> callback,
            string overrideUUID = null)
        {
            if (!isInitialized)
            {
                Debug.LogWarning("[Insert Affiliate] SDK not initialized");
                callback?.Invoke(null);
                return;
            }

#if !UNITY_IOS
            Debug.LogWarning("[Insert Affiliate] App Store Direct Integration is only available on iOS");
            callback?.Invoke(null);
            return;
#endif

            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(
                ReturnUserAccountTokenAndStoreExpectedTransactionCoroutine(callback, overrideUUID));
        }

        private static IEnumerator ReturnUserAccountTokenAndStoreExpectedTransactionCoroutine(
            Action<string> callback,
            string overrideUUID)
        {
            // Get or create the app account token
            string token = GetOrCreateUserAccountToken(overrideUUID);

            if (string.IsNullOrEmpty(token))
            {
                Debug.LogError("[Insert Affiliate] Failed to get user account token");
                callback?.Invoke(null);
                yield break;
            }

            // Store expected transaction on backend
            yield return StoreExpectedAppStoreTransactionCoroutine(token);

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] App account token ready: {token}");
            }

            callback?.Invoke(token);
        }

        /// <summary>
        /// Override the user account token for testing
        /// </summary>
        /// <param name="uuid">UUID string to use instead of generating one</param>
        public static void OverrideUserAccountToken(string uuid)
        {
            overrideAppAccountToken = uuid;

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] User account token overridden: {uuid}");
            }
        }

        /// <summary>
        /// Get or create the user account token (UUID)
        /// </summary>
        private static string GetOrCreateUserAccountToken(string overrideUUID = null)
        {
            // Use override if provided
            if (!string.IsNullOrEmpty(overrideUUID))
            {
                PlayerPrefs.SetString(KEY_APP_ACCOUNT_TOKEN, overrideUUID);
                PlayerPrefs.Save();
                return overrideUUID;
            }

            // Use static override if set
            if (!string.IsNullOrEmpty(overrideAppAccountToken))
            {
                PlayerPrefs.SetString(KEY_APP_ACCOUNT_TOKEN, overrideAppAccountToken);
                PlayerPrefs.Save();
                return overrideAppAccountToken;
            }

            // Check if token already exists
            string existingToken = PlayerPrefs.GetString(KEY_APP_ACCOUNT_TOKEN, string.Empty);

            if (!string.IsNullOrEmpty(existingToken))
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Using existing app account token: {existingToken}");
                }
                return existingToken;
            }

            // Generate new UUID
            string newToken = System.Guid.NewGuid().ToString().ToUpper();
            PlayerPrefs.SetString(KEY_APP_ACCOUNT_TOKEN, newToken);
            PlayerPrefs.Save();

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Generated new app account token: {newToken}");
            }

            return newToken;
        }

        /// <summary>
        /// Store expected App Store transaction on the backend
        /// </summary>
        private static IEnumerator StoreExpectedAppStoreTransactionCoroutine(string appAccountToken)
        {
            string affiliateIdentifier = ReturnInsertAffiliateIdentifier();

            if (string.IsNullOrEmpty(affiliateIdentifier))
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] No affiliate identifier - skipping expected transaction storage");
                }
                yield break;
            }

            // Prepare request payload
            var payload = new ExpectedTransactionPayload
            {
                companyId = companyCode,
                affiliateIdentifier = affiliateIdentifier,
                appAccountToken = appAccountToken
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            string url = $"{API_BASE_URL}{API_EXPECTED_TRANSACTION}";

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Storing expected transaction: {url}");
                Debug.Log($"[Insert Affiliate] Payload: {jsonPayload}");
            }

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    if (verboseLogging)
                    {
                        Debug.Log("[Insert Affiliate] Expected transaction stored successfully");
                        Debug.Log($"[Insert Affiliate] Response: {request.downloadHandler.text}");
                    }
                }
                else
                {
                    Debug.LogError($"[Insert Affiliate] Failed to store expected transaction: {request.error}");
                    Debug.LogError($"[Insert Affiliate] Response code: {request.responseCode}");

                    if (!string.IsNullOrEmpty(request.downloadHandler.text))
                    {
                        Debug.LogError($"[Insert Affiliate] Response: {request.downloadHandler.text}");
                    }
                }
            }
        }

        /// <summary>
        /// Get or create a unique device ID
        /// </summary>
        private static string GetOrCreateShortUniqueDeviceID()
        {
            if (PlayerPrefs.HasKey(KEY_SHORT_UNIQUE_DEVICE_ID))
            {
                return PlayerPrefs.GetString(KEY_SHORT_UNIQUE_DEVICE_ID);
            }

            // Generate a short unique device ID
            string guid = Guid.NewGuid().ToString();
            int hash = Math.Abs(guid.GetHashCode());
            string shortId = (hash % 0xFFFFFF).ToString("X6");

            PlayerPrefs.SetString(KEY_SHORT_UNIQUE_DEVICE_ID, shortId);
            PlayerPrefs.Save();

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Generated short unique device ID: {shortId}");
            }

            return shortId;
        }

        /// <summary>
        /// Set a short code for affiliate tracking with validation
        /// Validates the short code against the API before storing
        /// </summary>
        /// <param name="shortCode">The short code to validate and set</param>
        /// <param name="callback">Callback receives true if valid and stored, false otherwise</param>
        public static void SetShortCode(string shortCode, Action<bool> callback = null)
        {
            if (!isInitialized)
            {
                Debug.LogError("[Insert Affiliate] SDK not initialized. Call Initialize() first.");
                callback?.Invoke(false);
                return;
            }

            if (string.IsNullOrEmpty(shortCode))
            {
                Debug.LogWarning("[Insert Affiliate] Short code cannot be empty");
                callback?.Invoke(false);
                return;
            }

            string upperShortCode = shortCode.ToUpper();

            // Validate length (3-25 characters)
            if (upperShortCode.Length < 3 || upperShortCode.Length > 25)
            {
                Debug.LogError("[Insert Affiliate] Short code must be between 3 and 25 characters");
                callback?.Invoke(false);
                return;
            }

            // Validate alphanumeric
            if (!IsAlphanumeric(upperShortCode))
            {
                Debug.LogError("[Insert Affiliate] Short code must contain only letters and numbers");
                callback?.Invoke(false);
                return;
            }

            // Validate and fetch affiliate details from API
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(
                ValidateAndSetShortCodeCoroutine(upperShortCode, callback));
        }

        private static IEnumerator ValidateAndSetShortCodeCoroutine(string shortCode, Action<bool> callback)
        {
            string url = $"{API_BASE_URL}{API_CHECK_AFFILIATE}";

            var payload = new CheckAffiliatePayload
            {
                companyId = companyCode,
                affiliateCode = shortCode,
                trackUsage = true
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Validating short code: {shortCode}");
            }

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[Insert Affiliate] Error: Short code '{shortCode}' does not exist or validation failed.");
                    callback?.Invoke(false);
                    yield break;
                }

                try
                {
                    string responseText = request.downloadHandler.text;
                    AffiliateCheckResponse response = JsonUtility.FromJson<AffiliateCheckResponse>(responseText);

                    if (response != null && response.exists && response.affiliate != null)
                    {
                        Debug.Log($"[Insert Affiliate] Short code validated successfully for affiliate: {response.affiliate.affiliateName}");

                        // Store affiliate metadata
                        PlayerPrefs.SetString(KEY_AFFILIATE_EMAIL, response.affiliate.affiliateName ?? "");
                        PlayerPrefs.SetString(KEY_AFFILIATE_ID, response.affiliate.affiliateShortCode ?? "");
                        PlayerPrefs.SetString(KEY_COMPANY_NAME, "");
                        PlayerPrefs.SetString(KEY_DEEP_LINK_DATA, responseText);
                        PlayerPrefs.Save();

                        // Store the affiliate identifier
                        StoreInsertAffiliateIdentifier(shortCode, AffiliateAssociationSource.ShortCodeManual);

                        callback?.Invoke(true);
                    }
                    else
                    {
                        Debug.LogError($"[Insert Affiliate] Error: Short code '{shortCode}' does not exist or validation failed.");
                        callback?.Invoke(false);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Insert Affiliate] Failed to validate short code: {e.Message}");
                    callback?.Invoke(false);
                }
            }
        }

        /// <summary>
        /// Set affiliate identifier from a referring link
        /// </summary>
        public static void SetInsertAffiliateIdentifier(string referringLink, Action<string> callback = null)
        {
            if (!isInitialized)
            {
                Debug.LogError("[Insert Affiliate] SDK not initialized");
                callback?.Invoke(null);
                return;
            }

            if (string.IsNullOrEmpty(referringLink))
            {
                Debug.LogWarning("[Insert Affiliate] Referring link is empty");
                callback?.Invoke(null);
                return;
            }

            // Check if it's already a short code
            if (IsShortCode(referringLink))
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Referring link is already a short code: {referringLink}");
                }

                StoreInsertAffiliateIdentifier(referringLink);
                callback?.Invoke(referringLink);
                return;
            }

            // Convert deep link to short code via API
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(
                ConvertDeepLinkToShortCodeCoroutine(referringLink, callback));
        }

        private static IEnumerator ConvertDeepLinkToShortCodeCoroutine(string referringLink, Action<string> callback)
        {
            string encodedLink = UnityWebRequest.EscapeURL(referringLink);
            string url = $"{API_BASE_URL}{API_CONVERT_LINK}?companyId={companyCode}&deepLinkUrl={encodedLink}";

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[Insert Affiliate] Error converting link: {request.error}");
                    StoreInsertAffiliateIdentifier(referringLink);
                    callback?.Invoke(null);
                    yield break;
                }

                try
                {
                    string responseText = request.downloadHandler.text;

                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Raw API response: {responseText}");
                    }

                    // Handle different response formats
                    string shortLink = null;

                    // Try parsing as JSON object first
                    if (responseText.StartsWith("{"))
                    {
                        var response = JsonUtility.FromJson<ShortLinkResponse>(responseText);
                        shortLink = response?.shortLink;
                    }
                    // If it's a plain string (possibly quoted), use it directly
                    else
                    {
                        shortLink = responseText.Trim('"', ' ', '\n', '\r');
                    }

                    if (!string.IsNullOrEmpty(shortLink))
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Short link received: {shortLink}");
                        }

                        StoreInsertAffiliateIdentifier(shortLink);
                        callback?.Invoke(shortLink);
                    }
                    else
                    {
                        Debug.LogWarning($"[Insert Affiliate] Empty response, storing original link");
                        StoreInsertAffiliateIdentifier(referringLink);
                        callback?.Invoke(null);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Insert Affiliate] Failed to parse response: {e.Message}");
                    Debug.LogError($"[Insert Affiliate] Response text: {request.downloadHandler.text}");
                    StoreInsertAffiliateIdentifier(referringLink);
                    callback?.Invoke(null);
                }
            }
        }

        /// <summary>
        /// Store the affiliate identifier
        /// </summary>
        private static void StoreInsertAffiliateIdentifier(string referringLink, AffiliateAssociationSource source = AffiliateAssociationSource.ReferringLink)
        {
            string shortDeviceId = GetOrCreateShortUniqueDeviceID();
            string affiliateIdentifier = $"{referringLink}-{shortDeviceId}";

            // Check if same identifier is already stored
            string existingIdentifier = PlayerPrefs.GetString(KEY_INSERT_AFFILIATE_IDENTIFIER, string.Empty);

            if (existingIdentifier == affiliateIdentifier)
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Same affiliate identifier already stored: {affiliateIdentifier}");
                }
                return;
            }

            // Check for transfer prevention
            if (preventAffiliateTransfer && !string.IsNullOrEmpty(existingIdentifier))
            {
                // Extract the short code from the existing identifier (format: "SHORTCODE-deviceId")
                string existingShortCode = existingIdentifier.Contains("-")
                    ? existingIdentifier.Split('-')[0]
                    : existingIdentifier;

                if (existingShortCode != referringLink)
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Transfer blocked: existing affiliate \"{existingShortCode}\" protected from being replaced by \"{referringLink}\"");
                    }
                    // Fire callback with existing identifier and offer code
                    string existingOfferCode = PlayerPrefs.GetString(KEY_OFFER_CODE, string.Empty);
                    OnAffiliateIdentifierChanged?.Invoke(existingIdentifier, string.IsNullOrEmpty(existingOfferCode) ? null : existingOfferCode);
                    insertAffiliateIdentifierChangeCallback?.Invoke(existingIdentifier, string.IsNullOrEmpty(existingOfferCode) ? null : existingOfferCode);
                    return;
                }
            }

            // Store new identifier
            PlayerPrefs.SetString(KEY_INSERT_AFFILIATE_IDENTIFIER, affiliateIdentifier);

            // Store timestamp
            string timestamp = DateTime.UtcNow.ToString("o"); // ISO 8601 format
            PlayerPrefs.SetString(KEY_AFFILIATE_STORED_DATE, timestamp);
            PlayerPrefs.Save();

            if (verboseLogging)
            {
                if (!string.IsNullOrEmpty(existingIdentifier))
                {
                    Debug.Log($"[Insert Affiliate] Replaced identifier: {existingIdentifier} -> {affiliateIdentifier}");
                }
                else
                {
                    Debug.Log($"[Insert Affiliate] Stored new identifier: {affiliateIdentifier}");
                }
                Debug.Log($"[Insert Affiliate] Stored date: {timestamp}");
            }

            // Auto-fetch offer code for short codes, then notify listeners with both values
            if (IsShortCode(referringLink))
            {
                FetchOfferCode(referringLink, (fetchedOfferCode) =>
                {
                    // Notify listeners with both identifier and offer code
                    OnAffiliateIdentifierChanged?.Invoke(affiliateIdentifier, fetchedOfferCode);
                    insertAffiliateIdentifierChangeCallback?.Invoke(affiliateIdentifier, fetchedOfferCode);
                });
            }
            else
            {
                // Notify listeners without offer code
                OnAffiliateIdentifierChanged?.Invoke(affiliateIdentifier, null);
                insertAffiliateIdentifierChangeCallback?.Invoke(affiliateIdentifier, null);
            }

            // Report this new affiliate association to the backend (fire and forget)
            ReportAffiliateAssociationIfNeeded(affiliateIdentifier, source);
        }

        /// <summary>
        /// Get the current affiliate identifier (respects timeout)
        /// </summary>
        public static string ReturnInsertAffiliateIdentifier(bool ignoreTimeout = false)
        {
            string identifier = PlayerPrefs.GetString(KEY_INSERT_AFFILIATE_IDENTIFIER, string.Empty);

            if (string.IsNullOrEmpty(identifier))
            {
                return null;
            }

            // If ignoring timeout, return immediately
            if (ignoreTimeout)
            {
                return identifier;
            }

            // Check attribution timeout
            if (affiliateAttributionActiveTime.HasValue)
            {
                string storedDateStr = PlayerPrefs.GetString(KEY_AFFILIATE_STORED_DATE, string.Empty);

                if (!string.IsNullOrEmpty(storedDateStr))
                {
                    try
                    {
                        DateTime storedDate = DateTime.Parse(storedDateStr);
                        TimeSpan elapsed = DateTime.UtcNow - storedDate;

                        if (elapsed.TotalSeconds > affiliateAttributionActiveTime.Value)
                        {
                            if (verboseLogging)
                            {
                                Debug.Log($"[Insert Affiliate] Attribution expired ({elapsed.TotalSeconds}s > {affiliateAttributionActiveTime.Value}s)");
                            }
                            return null;
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Insert Affiliate] Failed to parse stored date: {e.Message}");
                    }
                }
            }

            return identifier;
        }

        /// <summary>
        /// Check if attribution is still valid
        /// </summary>
        public static bool IsAffiliateAttributionValid()
        {
            return !string.IsNullOrEmpty(ReturnInsertAffiliateIdentifier());
        }

        /// <summary>
        /// Get the date when affiliate was stored
        /// </summary>
        public static DateTime? GetAffiliateStoredDate()
        {
            string storedDateStr = PlayerPrefs.GetString(KEY_AFFILIATE_STORED_DATE, string.Empty);

            if (string.IsNullOrEmpty(storedDateStr))
            {
                return null;
            }

            try
            {
                return DateTime.Parse(storedDateStr);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Get the Unix timestamp (in milliseconds) when the affiliate attribution expires.
        /// Returns null if no attribution timeout is configured or no affiliate is stored.
        /// </summary>
        public static long? GetAffiliateExpiryTimestamp()
        {
            if (!affiliateAttributionActiveTime.HasValue)
            {
                return null;
            }

            DateTime? storedDate = GetAffiliateStoredDate();
            if (!storedDate.HasValue)
            {
                return null;
            }

            // Calculate expiry time: storedDate + timeout
            DateTime expiryDate = storedDate.Value.AddSeconds(affiliateAttributionActiveTime.Value);

            // Convert to Unix timestamp in milliseconds
            DateTime utcExpiry = expiryDate.Kind == DateTimeKind.Utc
                ? expiryDate
                : expiryDate.ToUniversalTime();
            DateTimeOffset expiryOffset = new DateTimeOffset(utcExpiry, TimeSpan.Zero);
            long expiryTimestamp = expiryOffset.ToUnixTimeMilliseconds();

            return expiryTimestamp;
        }

        /// <summary>
        /// Get stored affiliate email from deep link data
        /// </summary>
        public static string GetAffiliateEmail()
        {
            return PlayerPrefs.GetString(KEY_AFFILIATE_EMAIL, string.Empty);
        }

        /// <summary>
        /// Get stored affiliate ID from deep link data
        /// </summary>
        public static string GetAffiliateId()
        {
            return PlayerPrefs.GetString(KEY_AFFILIATE_ID, string.Empty);
        }

        /// <summary>
        /// Get stored company name from deep link data
        /// </summary>
        public static string GetCompanyName()
        {
            return PlayerPrefs.GetString(KEY_COMPANY_NAME, string.Empty);
        }

        /// <summary>
        /// Get the complete deep link data as JSON string
        /// </summary>
        public static string GetDeepLinkData()
        {
            return PlayerPrefs.GetString(KEY_DEEP_LINK_DATA, string.Empty);
        }

        /// <summary>
        /// Retrieve detailed information about an affiliate by their short code or deep link
        /// This method queries the API and does not store or set the affiliate identifier
        /// </summary>
        /// <param name="affiliateCode">The short code or deep link to look up</param>
        /// <param name="callback">Callback receives AffiliateDetailsPublic if found, null otherwise</param>
        public static void GetAffiliateDetails(string affiliateCode, Action<AffiliateDetailsPublic> callback)
        {
            if (!isInitialized)
            {
                Debug.LogError("[Insert Affiliate] SDK not initialized");
                callback?.Invoke(null);
                return;
            }

            if (string.IsNullOrEmpty(companyCode))
            {
                Debug.LogError("[Insert Affiliate] Company code is not set");
                callback?.Invoke(null);
                return;
            }

            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(
                GetAffiliateDetailsCoroutine(affiliateCode, callback));
        }

        private static IEnumerator GetAffiliateDetailsCoroutine(string affiliateCode, Action<AffiliateDetailsPublic> callback)
        {
            // Strip UUID from code if present (e.g., "ABC123-uuid" becomes "ABC123")
            string cleanCode = affiliateCode;
            if (affiliateCode.Contains("-"))
            {
                cleanCode = affiliateCode.Split('-')[0];
            }

            string url = $"{API_BASE_URL}{API_CHECK_AFFILIATE}";

            var payload = new CheckAffiliatePayload
            {
                companyId = companyCode,
                affiliateCode = cleanCode
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Getting affiliate details for: {cleanCode}");
            }

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] API Error ({request.responseCode}): {request.error}");
                    }
                    callback?.Invoke(null);
                    yield break;
                }

                try
                {
                    string responseText = request.downloadHandler.text;
                    AffiliateCheckResponse response = JsonUtility.FromJson<AffiliateCheckResponse>(responseText);

                    if (response != null && response.exists && response.affiliate != null)
                    {
                        var details = new AffiliateDetailsPublic
                        {
                            affiliateName = response.affiliate.affiliateName,
                            affiliateShortCode = response.affiliate.affiliateShortCode,
                            deeplinkUrl = response.affiliate.deeplinkurl
                        };

                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Successfully retrieved affiliate details for: {details.affiliateName}");
                        }

                        callback?.Invoke(details);
                    }
                    else
                    {
                        if (verboseLogging)
                        {
                            Debug.Log("[Insert Affiliate] Affiliate does not exist");
                        }
                        callback?.Invoke(null);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Insert Affiliate] Error fetching affiliate details: {e.Message}");
                    callback?.Invoke(null);
                }
            }
        }

        /// <summary>
        /// Get the current offer code
        /// </summary>
        public static string OfferCode
        {
            get { return PlayerPrefs.GetString(KEY_OFFER_CODE, string.Empty); }
        }

        /// <summary>
        /// Fetch offer code for an affiliate link
        /// </summary>
        /// <param name="affiliateLink">The affiliate short code</param>
        /// <param name="callback">Optional callback that receives the offer code (null if not found)</param>
        private static void FetchOfferCode(string affiliateLink, Action<string> callback = null)
        {
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(FetchOfferCodeCoroutine(affiliateLink, callback));
        }

        private static IEnumerator FetchOfferCodeCoroutine(string affiliateLink, Action<string> callback)
        {
            string encodedLink = UnityWebRequest.EscapeURL(affiliateLink);

            // Determine platform type (default to iOS)
            string platformType = "ios";
#if UNITY_ANDROID
            platformType = "android";
#endif

            // Build URL with company code and platform type
            string url = $"{API_BASE_URL}{API_OFFER_CODE}/{companyCode}/{encodedLink}?platformType={platformType}";

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Fetching offer code from: {url}");
            }

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] No offer code found for: {affiliateLink}");
                    }
                    callback?.Invoke(null);
                    yield break;
                }

                string rawOfferCode = request.downloadHandler.text.Trim();

                // Check for error responses before cleaning
                if (rawOfferCode.Contains("errorofferCodeNotFound") ||
                    rawOfferCode.Contains("errorAffiliateoffercodenotfoundinanycompany") ||
                    rawOfferCode.Contains("errorAffiliateoffercodenotfoundinanycompanyAffiliatelinkwas") ||
                    rawOfferCode.Contains("Routenotfound"))
                {
                    if (verboseLogging)
                    {
                        Debug.Log("[Insert Affiliate] Offer code not found");
                    }
                    callback?.Invoke(null);
                    yield break;
                }

                string offerCode = RemoveSpecialCharacters(rawOfferCode);
                PlayerPrefs.SetString(KEY_OFFER_CODE, offerCode);
                PlayerPrefs.Save();

                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Offer code stored: {offerCode}");
                }

                callback?.Invoke(offerCode);
            }
        }

        /// <summary>
        /// Track a custom event
        /// </summary>
        public static void TrackEvent(string eventName)
        {
            if (!isInitialized)
            {
                Debug.LogError("[Insert Affiliate] SDK not initialized");
                return;
            }

            string identifier = ReturnInsertAffiliateIdentifier();
            if (string.IsNullOrEmpty(identifier))
            {
                Debug.LogWarning("[Insert Affiliate] No valid affiliate identifier found or attribution expired");
                return;
            }

            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(TrackEventCoroutine(eventName, identifier));
        }

        private static IEnumerator TrackEventCoroutine(string eventName, string deepLinkParam)
        {
            var payload = new EventPayload
            {
                eventName = eventName,
                deepLinkParam = deepLinkParam,
                companyId = companyCode
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            using (UnityWebRequest request = new UnityWebRequest($"{API_BASE_URL}{API_TRACK_EVENT}", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Event tracked successfully: {eventName}");
                    }
                }
                else
                {
                    Debug.LogError($"[Insert Affiliate] Failed to track event: {request.error}");
                }
            }
        }

        /// <summary>
        /// Handle Insert Links deep link
        /// </summary>
        public static bool HandleInsertLinks(string url)
        {
            if (!isInitialized)
            {
                Debug.LogWarning("[Insert Affiliate] SDK not initialized");
                return false;
            }

            if (!insertLinksEnabled)
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] Insert Links is disabled");
                }
                return false;
            }

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Handling Insert Links URL: {url}");
            }

            // Check for ?insertAffiliate= query parameter (Android deep links)
            if (url.Contains("insertAffiliate="))
            {
                string param = null;
                int paramIndex = url.IndexOf("insertAffiliate=");
                if (paramIndex >= 0)
                {
                    param = url.Substring(paramIndex + 16);
                    int ampIndex = param.IndexOf('&');
                    if (ampIndex >= 0) param = param.Substring(0, ampIndex);
                    int hashIndex = param.IndexOf('#');
                    if (hashIndex >= 0) param = param.Substring(0, hashIndex);
                }

                if (!string.IsNullOrEmpty(param))
                {
                    string shortCode = param.Trim().ToUpperInvariant();
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Android query parameter detected - Short code: {shortCode}");
                    }
                    ValidateAndStoreShortCode(shortCode, companyCode, AffiliateAssociationSource.DeepLinkAndroid);
                    return true;
                }
            }

            // Parse and handle the URL
            if (url.StartsWith("ia-") || url.Contains("://insert-affiliate"))
            {
                // Custom URL scheme formats:
                //   ia-companycode://shortcode (legacy)
                //   ia-companycode://insert-affiliate?code=shortcode (new)
                string afterScheme = url.Substring(url.LastIndexOf("://") + 3);
                string shortCode = null;

                if (afterScheme.StartsWith("insert-affiliate"))
                {
                    int codeIndex = afterScheme.IndexOf("code=");
                    if (codeIndex >= 0)
                    {
                        shortCode = afterScheme.Substring(codeIndex + 5);
                        int ampIndex = shortCode.IndexOf('&');
                        if (ampIndex >= 0) shortCode = shortCode.Substring(0, ampIndex);
                    }
                }

                if (string.IsNullOrEmpty(shortCode))
                {
                    shortCode = afterScheme;
                }

                // Drop any query string or fragment so it can't end up in the stored code
                int junkIndex = shortCode.IndexOfAny(new[] { '?', '#', '&' });
                if (junkIndex >= 0) shortCode = shortCode.Substring(0, junkIndex);

                shortCode = shortCode.Trim('/').ToUpperInvariant();

                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Custom URL scheme detected - Short code: {shortCode}");
                }

                ValidateAndStoreShortCode(shortCode, companyCode, AffiliateAssociationSource.DeepLinkIos);
                return true;
            }
            else if (url.Contains("insertaffiliate.link"))
            {
                // Universal link formats:
                //   https://insertaffiliate.link/companycode/shortcode
                //   https://insertaffiliate.link/V1/companycode/shortcode (legacy)
                string[] pathComponents = url.Split('/');
                string linkCompanyCode = null;
                string shortCode = null;

                if (pathComponents.Length >= 6 && pathComponents[3] == "V1")
                {
                    linkCompanyCode = pathComponents[4];
                    shortCode = pathComponents[5];
                }
                else if (pathComponents.Length >= 5)
                {
                    linkCompanyCode = pathComponents[3];
                    shortCode = pathComponents[4];
                }

                if (shortCode != null)
                {
                    int queryIndex = shortCode.IndexOfAny(new[] { '?', '#' });
                    if (queryIndex >= 0) shortCode = shortCode.Substring(0, queryIndex);
                    shortCode = shortCode.ToUpperInvariant();
                }

                if (!string.IsNullOrEmpty(shortCode))
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Universal link detected - Company: {linkCompanyCode}, Short code: {shortCode}");
                    }

                    if (!string.IsNullOrEmpty(companyCode) && !string.IsNullOrEmpty(linkCompanyCode) && linkCompanyCode.ToLower() != companyCode.ToLower())
                    {
                        Debug.LogWarning($"[Insert Affiliate] URL company code ({linkCompanyCode}) doesn't match initialized company code ({companyCode})");
                    }

                    ValidateAndStoreShortCode(shortCode, linkCompanyCode, AffiliateAssociationSource.UniversalLink);
                    return true;
                }
                else
                {
                    Debug.LogWarning($"[Insert Affiliate] Invalid universal link format: {url}");
                }
            }
            else if (url.StartsWith("https://"))
            {
                string[] pathComponents = url.Split('/');
                if (pathComponents.Length >= 5)
                {
                    string linkCompanyCode = pathComponents[3];
                    string shortCode = pathComponents[4];

                    int queryIndex = shortCode.IndexOfAny(new[] { '?', '#' });
                    if (queryIndex >= 0) shortCode = shortCode.Substring(0, queryIndex);
                    shortCode = shortCode.Trim('/').ToUpperInvariant();

                    if (string.IsNullOrEmpty(companyCode) || linkCompanyCode.ToLower() != companyCode.ToLower())
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Custom domain link company code ({linkCompanyCode}) doesn't match initialized company code ({companyCode}), ignoring");
                        }
                        return false;
                    }

                    if (!string.IsNullOrEmpty(shortCode))
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Custom domain universal link detected - Short code: {shortCode}");
                        }

                        ValidateAndStoreShortCode(shortCode, companyCode, AffiliateAssociationSource.UniversalLink);
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Ask the backend to validate a short code from a link, then store the server's user code
        /// </summary>
        private static void ValidateAndStoreShortCode(string shortCode, string linkCompanyCode, AffiliateAssociationSource source)
        {
            // A bare "ia-co://insert-affiliate" link has no code, so there is nothing to look up
            if (string.IsNullOrEmpty(shortCode) || shortCode.StartsWith("INSERT-AFFILIATE", StringComparison.Ordinal))
            {
                if (verboseLogging)
                {
                    Debug.Log("[Insert Affiliate] Link has no short code, ignoring");
                }
                return;
            }

            // Storing the same identifier is a no-op, so skip the call (it counts as a click)
            string alreadyStored = $"{shortCode}-{GetOrCreateShortUniqueDeviceID()}";
            string existingIdentifier = PlayerPrefs.GetString(KEY_INSERT_AFFILIATE_IDENTIFIER, string.Empty);
            if (string.Equals(existingIdentifier, alreadyStored, StringComparison.OrdinalIgnoreCase))
            {
                if (verboseLogging)
                {
                    Debug.Log($"[Insert Affiliate] Short code '{shortCode}' is already stored, skipping lookup");
                }
                return;
            }

            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(ValidateAndStoreShortCodeCoroutine(shortCode, linkCompanyCode, source));
        }

        private static IEnumerator ValidateAndStoreShortCodeCoroutine(string shortCode, string linkCompanyCode, AffiliateAssociationSource source)
        {
            string url = $"{LINK_BASE_URL}{API_GET_DEEP_LINK_DATA}/{Uri.EscapeDataString(linkCompanyCode)}/{Uri.EscapeDataString(shortCode)}";

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Fetching deep link data from: {url}");
            }

            // When the server can't confirm or reject the code (network failure, server error, unreadable
            // response), keep the code from the link rather than lose the attribution. Only an explicit
            // "not found" from the server (404, or an error in the body) discards it.
            string unverifiedReason = null;
            DeepLinkDataLink deepLink = null;
            string responseText = null;

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 10;

                yield return request.SendWebRequest();

                if (request.responseCode == 404)
                {
                    Debug.LogError($"[Insert Affiliate] Deep link not found. Short code '{shortCode}' may not exist for company '{linkCompanyCode}'. Not storing it.");
                    yield break;
                }

                if (request.responseCode == 429)
                {
                    Debug.LogWarning($"[Insert Affiliate] Rate limited. The short code '{shortCode}' was not stored.");
                    yield break;
                }

                if (request.result == UnityWebRequest.Result.ConnectionError || request.responseCode == 0)
                {
                    Debug.LogError($"[Insert Affiliate] Error fetching deep link data: {request.error}");
                    unverifiedReason = "Could not reach the server";
                }
                else if (request.responseCode != 200)
                {
                    Debug.LogError($"[Insert Affiliate] API Error ({request.responseCode}): {request.downloadHandler?.text}");
                    unverifiedReason = "The server could not confirm the short code";
                }
                else
                {
                    responseText = request.downloadHandler?.text;
                }
            }

            if (unverifiedReason == null)
            {
                if (string.IsNullOrEmpty(responseText))
                {
                    unverifiedReason = "The server returned no data";
                }
                else
                {
                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Raw deep link API response: {responseText}");
                    }

                    DeepLinkDataResponse response = null;
                    try
                    {
                        response = JsonUtility.FromJson<DeepLinkDataResponse>(responseText);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Insert Affiliate] Failed to parse deep link data: {e.Message}");
                    }

                    if (response == null)
                    {
                        unverifiedReason = "The server response could not be parsed";
                    }
                    else if (!string.IsNullOrEmpty(response.error))
                    {
                        Debug.LogError($"[Insert Affiliate] API returned error: {response.error}. The short code '{shortCode}' was not found. Not storing it.");
                        yield break;
                    }
                    else if (response.data == null || response.data.deepLink == null || string.IsNullOrEmpty(response.data.deepLink.userCode))
                    {
                        unverifiedReason = "The server response did not include a user code";
                    }
                    else
                    {
                        deepLink = response.data.deepLink;
                    }
                }
            }

            if (deepLink == null)
            {
                Debug.LogWarning($"[Insert Affiliate] {unverifiedReason}. Storing short code '{shortCode}' from the link without server confirmation.");
                StoreInsertAffiliateIdentifier(shortCode, source);
                yield break;
            }

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] User code extracted: {deepLink.userCode}");
            }

            // Store affiliate metadata
            PlayerPrefs.SetString(KEY_AFFILIATE_EMAIL, deepLink.affiliateName ?? "");
            PlayerPrefs.SetString(KEY_AFFILIATE_ID, deepLink.userCode);
            PlayerPrefs.SetString(KEY_COMPANY_NAME, "");
            PlayerPrefs.SetString(KEY_DEEP_LINK_DATA, responseText);
            PlayerPrefs.Save();

            StoreInsertAffiliateIdentifier(deepLink.userCode, source);
        }

        /// <summary>
        /// Fetch deep link data from Insert Affiliate API
        /// </summary>
        private static void FetchDeepLinkData(string shortCode, AffiliateAssociationSource source = AffiliateAssociationSource.ReferringLink)
        {
            InsertAffiliateCoroutineRunner.Instance.StartCoroutine(FetchDeepLinkDataCoroutine(shortCode, source));
        }

        private static IEnumerator FetchDeepLinkDataCoroutine(string shortCode, AffiliateAssociationSource source)
        {
            string url = $"{API_BASE_URL}{API_CHECK_AFFILIATE}";

            // Prepare request payload
            var payload = new CheckAffiliatePayload
            {
                companyId = companyCode,
                affiliateCode = shortCode
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);

            if (verboseLogging)
            {
                Debug.Log($"[Insert Affiliate] Fetching affiliate details from: {url}");
                Debug.Log($"[Insert Affiliate] Payload: {jsonPayload}");
            }

            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[Insert Affiliate] Error fetching affiliate details: {request.error}");

                    if (request.responseCode == 404)
                    {
                        Debug.LogError($"[Insert Affiliate] Affiliate not found. Short code '{shortCode}' may not exist for company '{companyCode}'");
                    }

                    yield break;
                }

                try
                {
                    string responseText = request.downloadHandler.text;

                    if (verboseLogging)
                    {
                        Debug.Log($"[Insert Affiliate] Raw affiliate API response: {responseText}");
                    }

                    // Parse JSON response
                    AffiliateCheckResponse response = JsonUtility.FromJson<AffiliateCheckResponse>(responseText);

                    if (response != null && response.exists && response.affiliate != null)
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Affiliate found: {response.affiliate.affiliateName}");
                            Debug.Log($"[Insert Affiliate] Short code: {response.affiliate.affiliateShortCode}");
                            Debug.Log($"[Insert Affiliate] Deep link: {response.affiliate.deeplinkurl}");
                        }

                        // Store affiliate metadata
                        PlayerPrefs.SetString(KEY_AFFILIATE_EMAIL, response.affiliate.affiliateName ?? "");
                        PlayerPrefs.SetString(KEY_AFFILIATE_ID, response.affiliate.affiliateShortCode ?? "");
                        PlayerPrefs.SetString(KEY_COMPANY_NAME, "");  // Not provided by this endpoint
                        PlayerPrefs.SetString(KEY_DEEP_LINK_DATA, responseText);
                        PlayerPrefs.Save();

                        // Store the affiliate identifier using the short code
                        StoreInsertAffiliateIdentifier(shortCode, source);
                    }
                    else
                    {
                        if (verboseLogging)
                        {
                            Debug.Log($"[Insert Affiliate] Affiliate not found or doesn't exist");
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Insert Affiliate] Failed to parse affiliate data: {e.Message}");
                }
            }
        }

        // Helper Methods
        private static bool IsShortCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 3 || code.Length > 25)
            {
                return false;
            }

            return IsAlphanumeric(code);
        }

        private static bool IsAlphanumeric(string str)
        {
            foreach (char c in str)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    return false;
                }
            }
            return true;
        }

        private static string RemoveSpecialCharacters(string str)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in str)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        // JSON Response Classes
        [Serializable]
        private class ShortLinkResponse
        {
            public string shortLink;
        }

        [Serializable]
        private class EventPayload
        {
            public string eventName;
            public string deepLinkParam;
            public string companyId;
        }

        [Serializable]
        private class CheckAffiliatePayload
        {
            public string companyId;
            public string affiliateCode;
            public bool trackUsage;
        }

        [Serializable]
        private class AffiliateCheckResponse
        {
            public bool exists;
            public string searchType;
            public AffiliateDetails affiliate;
        }

        [Serializable]
        private class DeepLinkDataResponse
        {
            public string error;
            public DeepLinkDataBody data;
        }

        [Serializable]
        private class DeepLinkDataBody
        {
            public DeepLinkDataLink deepLink;
        }

        [Serializable]
        private class DeepLinkDataLink
        {
            public string userCode;
            public string affiliateName;
        }

        [Serializable]
        private class AffiliateDetails
        {
            public string affiliateName;
            public string affiliateShortCode;
            public string deeplinkurl;
        }

        [Serializable]
        private class ExpectedTransactionPayload
        {
            public string companyId;
            public string affiliateIdentifier;
            public string appAccountToken;
        }

        [Serializable]
        private class SdkInitPayload
        {
            public string companyId;
        }

        [Serializable]
        private class AffiliateAssociationPayload
        {
            public string companyId;
            public string affiliateIdentifier;
            public string source;
            public string timestamp;
        }
    }

    /// <summary>
    /// Public class containing affiliate details returned from the API
    /// </summary>
    [Serializable]
    public class AffiliateDetailsPublic
    {
        public string affiliateName;
        public string affiliateShortCode;
        public string deeplinkUrl;
    }
}
