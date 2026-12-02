namespace MauiWebber;

public static class MauiWebberEventHub {
    public static event EventHandler<object>? Published;
    public static void Publish(object value) => Published?.Invoke(null, value);

    /// <summary>
    /// High-rate sensor samples (e.g. compass). Delivered to the page as `mauiwebber:sensor` DOM events, not
    /// logged, not sequenced, and coalesced to the latest sample, so a slow WebView never builds a backlog.
    /// </summary>
    public static event EventHandler<object>? SensorPublished;
    public static void PublishSensor(object value) => SensorPublished?.Invoke(null, value);
}
