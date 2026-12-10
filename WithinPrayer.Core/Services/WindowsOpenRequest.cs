namespace WithinPrayer.Core.Services;

/// <summary>
/// "Open the app at this page" from another process of the same package (the Widgets Board provider's Customize).
/// The provider writes the route to a small file and starts the app if it is not running; the app takes the request
/// when it starts and while it runs (it watches the file), shows its window and opens the page. A file instead of a
/// second launch, because a second launch would start a second copy of the app.
/// </summary>
public static class WindowsOpenRequest {
    public const string FileName = "open-route.txt";

    public static string PathIn(string dataRoot) => Path.Combine(dataRoot, FileName);

    public static void Write(string dataRoot, string route) {
        Directory.CreateDirectory(dataRoot);
        var path = PathIn(dataRoot);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, route);
        File.Move(temporary, path, true);
    }

    /// <summary>Takes the waiting request (once). Only app routes ("/...") are accepted.</summary>
    public static string? TryTake(string dataRoot) {
        var path = PathIn(dataRoot);
        try {
            if (!File.Exists(path)) return null;
            var route = File.ReadAllText(path).Trim();
            File.Delete(path);
            return route.StartsWith('/') && !route.StartsWith("//", StringComparison.Ordinal) ? route : null;
        } catch (IOException) {
            return null;
        } catch (UnauthorizedAccessException) {
            return null;
        }
    }
}
