using System.IO;
using System.Text;
using System.Text.Json;

namespace ZS2Forge
{
    /// <summary>
    /// 读 scripts/*.js 丢给游戏执行。
    /// 脚本不进 probe.js，所以改脚本不用重启游戏、也不用重新编译工具。
    /// </summary>
    public static class ScriptRunner
    {
        public static string Dir => Path.Combine(AppContext.BaseDirectory, "scripts");

        public static async Task<string> RunAsync(string name, string argsJson)
        {
            Directory.CreateDirectory(Dir);

            var file = Path.Combine(Dir, name);
            if (!File.Exists(file)) throw new Exception($"脚本不存在：{file}");

            var body = File.ReadAllText(file, Encoding.UTF8);

            // $args 注入脚本作用域，脚本里直接写 $args.xxx
            var code = "var $args = " + (string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson) + ";\n" + body;

            var payload = "{\"code\":\"" + JsonEncodedText.Encode(code) + "\"}";

            return await App.Host.SendCommandAsync("console.eval", payload, quiet: false);
        }
    }
}
