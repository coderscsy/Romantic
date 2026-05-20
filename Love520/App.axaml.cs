using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Love520;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            // 不显示任何 MainWindow,直接启动六阶段编舞。
            // ShutdownMode = OnLastWindowClose,便利贴全部关掉后应用自动退出。
            Dispatcher.UIThread.Post(() => new ExplosionRunner().Start(),
                                     DispatcherPriority.Background);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
