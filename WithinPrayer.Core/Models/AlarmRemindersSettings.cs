using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

public sealed record AlarmRemindersSettings {
    public List<string> DisabledBuiltInIds { get; init; } = new();
    public List<AlarmUserReminderItem> UserItems { get; init; } = new();
}
