using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal sealed class McpSettings
{
    public string endpoint { get; set; }
    public string key { get; set; }
    public string mode { get; set; }
    public string model { get; set; }

    internal static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModelBench");
    private static readonly string Config = Path.Combine(Data, "mcp-settings.dpapi");

    internal void Validate()
    {
        if (mode != "chat" && mode != "responses") throw new UserError("接口格式必须为 chat 或 responses。");
        BenchApi.Endpoint(endpoint ?? "", mode);
        BenchApi.ValidateKey(key ?? "");
        if (String.IsNullOrWhiteSpace(model) || model.Length > 200) throw new UserError("请填写该渠道的模型 ID。");
    }

    internal void Save()
    {
        Validate();
        byte[] data = Encoding.UTF8.GetBytes(BenchApi.Json().Serialize(this));
        byte[] secret;
        try { secret = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser); }
        finally { Array.Clear(data, 0, data.Length); }
        Directory.CreateDirectory(Data);
        string temp = Path.Combine(Data, Guid.NewGuid().ToString("N") + ".dpapi.tmp");
        try
        {
            File.WriteAllBytes(temp, secret);
            if (File.Exists(Config)) File.Replace(temp, Config, null);
            else File.Move(temp, Config);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Clear() { File.Delete(Config); }

    internal static McpSettings Load()
    {
        string envUrl = Environment.GetEnvironmentVariable("MODELBENCH_API_URL");
        string envKey = Environment.GetEnvironmentVariable("MODELBENCH_API_KEY");
        if (envUrl != null || envKey != null)
            return new McpSettings { endpoint = envUrl, key = envKey, model = Environment.GetEnvironmentVariable("MODELBENCH_MODEL"), mode = Environment.GetEnvironmentVariable("MODELBENCH_API_MODE") ?? "chat" };
        if (!File.Exists(Config)) throw new UserError("未配置旧版 MCP 外部 API 工具。当前 Agent 自检请使用 start_self_check 和 submit_self_check，无需 API 配置。");
        try
        {
            byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(Config), null, DataProtectionScope.CurrentUser);
            try { return BenchApi.Json().Deserialize<McpSettings>(Encoding.UTF8.GetString(data)); }
            finally { Array.Clear(data, 0, data.Length); }
        }
        catch (Exception) { throw new UserError("无法读取旧版 MCP 外部 API 配置。当前 Agent 自检不使用这套配置。"); }
    }
}
