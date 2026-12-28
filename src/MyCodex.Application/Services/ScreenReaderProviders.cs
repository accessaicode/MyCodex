using MyCodex.Domain.Enums;

namespace MyCodex.Application.Services
{
    public static class ScreenReaderProviders
    {
        public static ScreenReaderProviderKind Normalize(ScreenReaderProviderKind provider)
        {
            switch (provider)
            {
                // Older settings stored the two retired BaoYi interfaces as 1 and 4.
                case (ScreenReaderProviderKind)1:
                case (ScreenReaderProviderKind)4:
                    return ScreenReaderProviderKind.BaoYiWebApi;
                case ScreenReaderProviderKind.BaoYiWebApi:
                case ScreenReaderProviderKind.Zdsr:
                case ScreenReaderProviderKind.Nvda:
                    return provider;
                default:
                    return ScreenReaderProviderKind.Auto;
            }
        }
    }
}
