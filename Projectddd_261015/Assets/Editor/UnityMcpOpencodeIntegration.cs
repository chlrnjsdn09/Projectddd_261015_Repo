using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Edit &gt; Project Settings &gt; AI &gt; Unity MCP Server &gt; Integrations 목록에 "opencode"를 등록한다.
///
/// com.unity.ai.assistant 패키지의 클라이언트 목록(McpClients.cs)은 하드코딩되어 있어
/// opencode가 포함되어 있지 않다. 따라서 리플렉션으로 클라이언트 목록에 주입한다.
///
/// 또한 opencode가 실제로 Unity relay에 연결되도록 opencode 설정 파일(mcp.servers)과
/// Unity가 검사하는 설정 파일(mcpServers)을 함께 관리한다.
///
/// 주의: opencode의 설정 스키마는 mcp.servers 만 허용한다. 최상위 "mcpServers" 키가 들어가면
/// opencode 설정 전체 로딩이 실패하므로, Unity용 항목은 별도 파일(unity-mcp.json)에 기록한다.
/// </summary>
[InitializeOnLoad]
static class UnityMcpOpencodeIntegration
{
    const string ClientName = "opencode";
    const string McpAssemblyName = "Unity.AI.MCP.Editor";
    const string IntegrationKey = "unity-mcp";

    static UnityMcpOpencodeIntegration()
    {
        // 에디터 로드 시 즉시 등록을 시도하고, 임포트/컴파일이 끝난 뒤에도 다시 시도한다.
        Register();
        EditorApplication.delayCall += Register;
        EditorApplication.update += RegisterOnceOnUpdate;
    }

    static void RegisterOnceOnUpdate()
    {
        EditorApplication.update -= RegisterOnceOnUpdate;
        Register();
    }

    static void Register()
    {
        try
        {
            string projectPath = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string relay = GetRelayPath();
            if (string.IsNullOrEmpty(relay) || !File.Exists(relay))
            {
                Debug.LogWarning($"[Unity MCP] relay binary not found. Open Project Settings > AI > Unity MCP Server and install the server.");
                return;
            }

            string[] relayArgs =
            {
                "--mcp",
                "--name", ClientName,
                "--project-path", projectPath
            };

            EnsureOpencodeConfig(projectPath, relay, relayArgs);
            EnsureUnityFacingConfig(relay, relayArgs);
            RegisterClientEntry(relay);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Unity MCP] failed to register '{ClientName}': {e.Message}");
        }
    }

    /// <summary>
    /// opencode가 읽는 설정 파일(opencode.json)에 mcp.servers 항목을 보장한다.
    /// 이미 존재하면 파일을 건드리지 않는다.
    /// </summary>
    static void EnsureOpencodeConfig(string projectPath, string relay, string[] relayArgs)
    {
        string configPath = Path.Combine(projectPath, "opencode.json");
        JObject root;

        if (File.Exists(configPath))
        {
            string content = File.ReadAllText(configPath);
            if (string.IsNullOrWhiteSpace(content))
                return;
            root = JObject.Parse(content);
        }
        else
        {
            root = new JObject();
        }

        if (root["$schema"] == null)
            root["$schema"] = "https://opencode.ai/config.json";

        // mcp.servers 경로가 없으면 생성
        if (root["mcp"] == null)
            root["mcp"] = new JObject();
        if (root["mcp"]["servers"] == null)
            root["mcp"]["servers"] = new JObject();

        var servers = root["mcp"]["servers"];
        if (servers[IntegrationKey] != null)
            return; // 이미 설정됨

        var command = new JArray(relay);
        foreach (string arg in relayArgs)
            command.Add(arg);

        servers[IntegrationKey] = new JObject
        {
            ["type"] = "local",
            ["command"] = command,
            ["cwd"] = projectPath
        };

        File.WriteAllText(configPath, root.ToString(Newtonsoft.Json.Formatting.Indented));
        Debug.Log($"[Unity MCP] added '{IntegrationKey}' MCP server to {configPath}");
    }

    /// <summary>
    /// Unity MCP Server 화면이 검사하는 형식(mcpServers)의 별도 설정 파일을 만든다.
    /// opencode.json 을 오염시키지 않기 위해 이 파일만 사용한다.
    /// </summary>
    static void EnsureUnityFacingConfig(string relay, string[] relayArgs)
    {
        string configDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".config", "opencode");
        Directory.CreateDirectory(configDir);

        string configPath = Path.Combine(configDir, "unity-mcp.json");

        var args = new JArray();
        foreach (string arg in relayArgs)
            args.Add(arg);

        var entry = new JObject
        {
            ["command"] = relay,
            ["args"] = args,
            ["env"] = new JObject()
        };

        var root = new JObject
        {
            ["mcpServers"] = new JObject
            {
                [IntegrationKey] = entry
            }
        };

        File.WriteAllText(configPath, root.ToString(Newtonsoft.Json.Formatting.Indented));
    }

    /// <summary>
    /// Unity MCP Server의 클라이언트 목록(Integrations)에 opencode 항목을 주입한다.
    /// </summary>
    static void RegisterClientEntry(string relay)
    {
        Assembly asm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == McpAssemblyName);
        if (asm == null)
            return;

        Type managerType = asm.GetType("Unity.AI.MCP.Editor.Settings.MCPClientManager");
        if (managerType == null)
            return;

        FieldInfo clientsField = managerType.GetField("mcpClients",
            BindingFlags.NonPublic | BindingFlags.Static);
        if (clientsField == null)
            return;

        object clientsInstance = clientsField.GetValue(null);
        Type clientsType = clientsInstance.GetType();

        // McpClients.clients 는 프로퍼티가 아닌 공개 필드다.
        FieldInfo clientsListField = clientsType.GetField("clients");
        PropertyInfo clientsListProperty = clientsType.GetProperty("clients");
        var clientsList = (clientsListField != null
            ? clientsListField.GetValue(clientsInstance)
            : clientsListProperty?.GetValue(clientsInstance)) as IList;
        if (clientsList == null)
            return;

        foreach (object existing in clientsList)
        {
            var nameField = existing.GetType().GetField("name");
            if (nameField != null && (string)nameField.GetValue(existing) == ClientName)
                return; // 이미 등록됨
        }

        Type clientType = asm.GetType("Unity.AI.MCP.Editor.Models.McpClient");
        Type mcpTypesType = asm.GetType("Unity.AI.MCP.Editor.Models.McpTypes");
        if (clientType == null || mcpTypesType == null)
            return;

        object client = Activator.CreateInstance(clientType);

        string unityFacingConfig = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".config", "opencode", "unity-mcp.json");

        clientType.GetField("name").SetValue(client, ClientName);
        clientType.GetField("windowsConfigPath").SetValue(client, unityFacingConfig);
        clientType.GetField("macConfigPath").SetValue(client, unityFacingConfig);
        clientType.GetField("linuxConfigPath").SetValue(client, unityFacingConfig);
        clientType.GetField("serversJsonKey").SetValue(client, "mcpServers");
        clientType.GetField("configStatus").SetValue(client, "Not Configured");
        clientType.GetField("mcpType").SetValue(client, Enum.Parse(mcpTypesType, "ClaudeDesktop"));

        clientsList.Add(client);
        Debug.Log($"[Unity MCP] registered '{ClientName}' in Project Settings > AI > Unity MCP Server > Integrations");
    }

    /// <summary>
    /// Unity relay 바이너리 경로를 반환한다.
    /// </summary>
    static string GetRelayPath()
    {
        string relayDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".unity", "relay");

        if (Application.platform == RuntimePlatform.WindowsEditor)
            return Path.Combine(relayDir, "relay_win.exe");
        if (Application.platform == RuntimePlatform.OSXEditor)
        {
            string arch = IntPtr.Size == 8 ? "arm64" : "x64";
            return Path.Combine(relayDir, $"relay_mac_{arch}.app", "Contents", "MacOS", $"relay_mac_{arch}");
        }
        return Path.Combine(relayDir, "relay_linux");
    }
}
