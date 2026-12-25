namespace PKForge.Domain;

/// <summary>Android has no file picker to open, or refuses to open it. The message is written for the player.</summary>
public sealed class NoPickerException(Exception? inner = null)
    : InvalidOperationException("PKForge can't open a file picker on this device. Turn the Files app on in Android's settings.", inner);
