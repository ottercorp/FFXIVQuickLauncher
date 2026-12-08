using XIVLauncher.Services;

namespace XIVLauncher.Support
{
    public static class SupportLinks
    {
        public static void OpenDiscord()
        {
            AppServices.Shell.OpenUrl("https://discord.gg/QSDmvXG");
        }

        public static void OpenFaq()
        {
            AppServices.Shell.OpenUrl("https://ottercorp.github.io/faq");
        }

        public static void OpenQQChannel()
        {
            AppServices.Shell.OpenUrl("https://qun.qq.com/qqweb/qunpro/share?inviteCode=CZtWN");
        }
    }
}
