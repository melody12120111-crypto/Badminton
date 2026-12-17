using System;
using System.Collections;

namespace BadmintonGame.Weather
{
    public interface IWeatherProvider
    {
        string ProviderName { get; }
        bool IsSimulated { get; }
        IEnumerator FetchWeatherAsync(string locationOrStationId, Action<WeatherData> onSuccess, Action<string> onError);
    }
}
