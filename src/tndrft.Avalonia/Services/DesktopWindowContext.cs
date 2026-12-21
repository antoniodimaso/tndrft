using Avalonia.Controls;

namespace tndrft.Avalonia.Services;

public sealed class DesktopWindowContext
{
    public Window? MainWindow { get; private set; }

    public void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (MainWindow is not null) throw new InvalidOperationException("The desktop window context is already attached.");
        MainWindow = window;
    }

    public Window RequireMainWindow()
        => MainWindow ?? throw new InvalidOperationException("The main window has not been attached yet.");
}
