using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml;

namespace WithinPrayer.Services;

[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class LocExtension : IMarkupExtension {
    public string Key { get; set; } = "";

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) {
        return new Binding($"[{Key}]", source: LocalizationResources.Instance);
    }
}
