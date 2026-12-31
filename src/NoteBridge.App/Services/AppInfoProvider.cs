using System.Globalization;
using System.Reflection;
using NoteBridge.Core.Services;

namespace NoteBridge.App.Services
{
    /// <summary>
    /// 実行中のアプリのバージョンなどの情報を取得するクラス。
    /// </summary>
    public static class AppInfoProvider
    {
        /// <summary>使用しているソフトウェアのライセンス表示のファイル名。</summary>
        private const string THIRD_PARTY_NOTICES_FILE_NAME = "ThirdPartyNotices.txt";

        /// <summary>
        /// 使い方ガイド（UserGuide.md、UserGuide_ja.md）と
        /// リリースノート（ReleaseNotes.md、ReleaseNotes_ja.md）のあるフォルダーの URL。
        /// </summary>
        private const string DOCUMENTS_BASE_URL = "https://github.com/SystemAzmax/NoteBridge/blob/master/docs";

        /// <summary>開発者のアプリを紹介するページ（日本語）の URL。</summary>
        private const string APP_LIST_URL = "https://systemazmax.com/apps/";

        /// <summary>
        /// Microsoft Store の発行元の表示名。
        /// Package.appxmanifest の PublisherDisplayName と同じにします。違っていると、アプリの一覧が空になります。
        /// </summary>
        private const string STORE_PUBLISHER_NAME = "あずま屋";

        /// <summary>このアプリのストア ID。</summary>
        private const string STORE_ID = "9P35M7CMFSW9";

        /// <summary>
        /// 使用しているソフトウェアのライセンス表示のファイルのパスを取得します。
        /// ファイルはアプリと同じフォルダーに配置されます。
        /// </summary>
        public static string ThirdPartyNoticesPath =>
            Path.Combine(AppContext.BaseDirectory, THIRD_PARTY_NOTICES_FILE_NAME);

        /// <summary>
        /// 表示言語（日本語なら日本語版、それ以外は英語版）の使い方ガイドの URL を取得します。
        /// </summary>
        public static string UserGuideUrl =>
            AppAboutInfo.CreateUserGuideUrl(DOCUMENTS_BASE_URL, CultureInfo.CurrentUICulture);

        /// <summary>
        /// 表示言語（日本語なら日本語版、それ以外は英語版）のリリースノートの URL を取得します。
        /// </summary>
        public static string ReleaseNotesUrl =>
            AppAboutInfo.CreateReleaseNotesUrl(DOCUMENTS_BASE_URL, CultureInfo.CurrentUICulture);

        /// <summary>
        /// 開発者のほかのアプリを紹介するページの URL を取得します。
        /// 日本語なら開発者のサイト、それ以外は Microsoft Store の発行元のアプリの一覧です。
        /// </summary>
        public static string MoreAppsUrl =>
            AppAboutInfo.CreateMoreAppsUrl(APP_LIST_URL, STORE_PUBLISHER_NAME, CultureInfo.CurrentUICulture);

        /// <summary>
        /// Microsoft Store の、このアプリの評価とレビューを書く画面の URL を取得します。
        /// </summary>
        public static string StoreReviewUrl => AppAboutInfo.CreateStoreReviewUrl(STORE_ID);

        /// <summary>
        /// アプリ名を取得します。
        /// 表示言語が日本語の場合は日本語名、それ以外の場合は英語名を返します。
        /// </summary>
        /// <returns>アプリ名。</returns>
        public static string GetProductName() => AppDisplayName.GetCurrent();

        /// <summary>
        /// アプリのバージョン（Package.appxmanifest の Identity の Version）を取得します。
        /// パッケージなしのビルド（テストとスクリーンショットの作成用）では、
        /// アプリの csproj の Version から作られるアセンブリのバージョンを返します。
        /// </summary>
        /// <returns>バージョン。</returns>
        public static Version GetVersion()
        {
            try
            {
                var version = Windows.ApplicationModel.Package.Current.Id.Version;
                return new Version(version.Major, version.Minor, version.Build, version.Revision);
            }
            catch (Exception)
            {
                // パッケージなしのビルドでは Package.Current を使えないため、
                // アセンブリのバージョンを使う
                return typeof(AppInfoProvider).Assembly.GetName().Version
                    ?? new Version(0, 0, 0, 0);
            }
        }

        /// <summary>
        /// 「このアプリについて」の本文を作成します。
        /// </summary>
        /// <returns>アプリ名・バージョン・著作権表記を含む本文。</returns>
        public static string CreateAboutMessage()
        {
            var copyright = typeof(AppInfoProvider).Assembly
                .GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;

            return AppAboutInfo.CreateMessage(
                GetProductName(),
                GetVersion(),
                copyright);
        }
    }
}
