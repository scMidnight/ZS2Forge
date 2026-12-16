using ZS2Forge.Bridge;
using System.Configuration;
using System.Data;
using System.Windows;

namespace ZS2Forge
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        // static 属性 ≈ Java 的静态字段 + getter；null! 表示"我保证初始化前不会被读"
        public static BridgeHost Host { get; private set; } = null!;

        // async void 只用于事件处理器（WPF 启动事件没法返回 Task）
        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            Host = new BridgeHost();

            // += 是"订阅事件"，等价 Java 的 addListener(new Consumer<String>(){...})
            // 先输出到 VS 调试窗口
            Host.OnLog += s => System.Diagnostics.Debug.WriteLine(s);

            try
            {
                // 起服务器，几毫秒就返回
                await Host.StartAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"服务端启动失败：\n\n{ex.Message}", "启动错误");
                Shutdown();
                return;
            }

            // 服务器起来了才开窗口
            new MainWindow().Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // 用 Task.Run 包一层再 Wait：避免 StopAsync 的 await 试图回到 UI 线程造成死锁
            try { Task.Run(async () => await Host.DisposeAsync()).Wait(TimeSpan.FromSeconds(3)); } catch { }
            base.OnExit(e);
        }
    }

}
