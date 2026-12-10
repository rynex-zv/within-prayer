namespace WithinPrayer.Services;

public interface IWindowsBackgroundModeService {
    bool IsSupported { get; }
    bool IsEnabled();
    bool SetEnabled(bool enabled);
}

