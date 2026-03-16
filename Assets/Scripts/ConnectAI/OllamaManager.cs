using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

// ─────────────────────────────────────────────
//  数据结构：与 Ollama /api/chat 的 JSON 一一对应
// ─────────────────────────────────────────────

[Serializable]
public class OllamaMessage
{
    public string role;     // "system" | "user" | "assistant"
    public string content;

    public OllamaMessage(string role, string content)
    {
        this.role = role;
        this.content = content;
    }
}

[Serializable]
public class OllamaChatRequest
{
    public string model;
    public List<OllamaMessage> messages;
    public bool stream;

    public OllamaChatRequest(string model, List<OllamaMessage> messages, bool stream)
    {
        this.model = model;
        this.messages = messages;
        this.stream = stream;
    }
}

// 非流式响应：Ollama 一次返回完整 JSON
[Serializable]
public class OllamaChatResponse
{
    public OllamaMessage message;   // message.content 是完整回复
    public bool done;
}

// 流式响应：每一行是一个独立的 JSON chunk
[Serializable]
public class OllamaChatChunk
{
    public OllamaMessage message;   // message.content 是本次 delta
    public bool done;
}

// ─────────────────────────────────────────────
//  OllamaManager：单例，负责所有与 Ollama 的通信
// ─────────────────────────────────────────────

public class OllamaManager : MonoBehaviour
{
    // ── 可在 Inspector 里修改的配置 ──────────────
    [Header("Ollama 配置")]
    [Tooltip("Ollama 服务地址，默认本地")]
    [SerializeField] private string baseUrl = "http://localhost:11434";

    [Tooltip("使用的模型名称，需已通过 ollama pull 拉取")]
    [SerializeField] private string modelName = "llama3";

    [Tooltip("请求超时时间（秒）")]
    [SerializeField] private int timeoutSec = 120;

    // ── 单例 ─────────────────────────────────────
    public static OllamaManager Instance { get; private set; }

    // ── 私有成员 ─────────────────────────────────
    private HttpClient _httpClient;
    private SynchronizationContext _mainThreadContext;  // 用于将回调切回主线程

    // ─────────────────────────────────────────────
    //  生命周期
    // ─────────────────────────────────────────────

    private void Awake()
    {
        // 单例保护
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // 在 Awake（主线程）里捕获 Unity 的同步上下文
        // 之后子线程可以通过 _mainThreadContext.Post() 切回主线程
        _mainThreadContext = SynchronizationContext.Current;

        // HttpClient 应当复用，不要每次请求都 new 一个
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(timeoutSec)
        };
    }

    private void OnDestroy()
    {
        _httpClient?.Dispose();
    }

    // ─────────────────────────────────────────────
    //  公开属性：允许外部读取/覆盖当前模型名
    // ─────────────────────────────────────────────

    public string ModelName
    {
        get => modelName;
        set => modelName = value;
    }

    // ─────────────────────────────────────────────
    //  非流式接口
    //  用法：await OllamaManager.Instance.ChatAsync(history)
    //  返回：完整回复字符串；失败时返回 null
    // ─────────────────────────────────────────────

    public async Task<string> ChatAsync(
        List<OllamaMessage> messages,
        string model = null,
        CancellationToken cancellationToken = default)
    {
        string url = $"{baseUrl}/api/chat";
        string payload = BuildPayload(messages, model ?? modelName, stream: false);

        HttpResponseMessage httpResponse;
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            httpResponse = await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[OllamaManager] 请求失败: {ex.Message}");
            return null;
        }

        if (!httpResponse.IsSuccessStatusCode)
        {
            Debug.LogError($"[OllamaManager] HTTP 错误: {httpResponse.StatusCode}");
            return null;
        }

        string responseBody = await httpResponse.Content.ReadAsStringAsync();

        // 解析 JSON → 取 message.content
        OllamaChatResponse parsed = JsonUtility.FromJson<OllamaChatResponse>(responseBody);
        if (parsed?.message == null)
        {
            Debug.LogError($"[OllamaManager] 解析响应失败，原始内容: {responseBody}");
            return null;
        }

        return parsed.message.content;
    }

    // ─────────────────────────────────────────────
    //  流式接口
    //  用法：await OllamaManager.Instance.ChatStreamAsync(
    //            history,
    //            onChunk: (delta) => { /* 每次收到一段文字，已在主线程 */ },
    //            onComplete: (full)  => { /* 全部完成，已在主线程 */ },
    //            onError:   (err)   => { /* 出错，已在主线程 */ }
    //        );
    // ─────────────────────────────────────────────

    public async Task ChatStreamAsync(
        List<OllamaMessage> messages,
        Action<string> onChunk,            // 每个 delta 片段（主线程）
        Action<string> onComplete = null, // 全部文字拼完后（主线程）
        Action<string> onError = null, // 错误信息（主线程）
        string model = null,
        CancellationToken cancellationToken = default)
    {
        string url = $"{baseUrl}/api/chat";
        string payload = BuildPayload(messages, model ?? modelName, stream: true);

        HttpResponseMessage httpResponse;
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            // 流式必须使用 ResponseHeadersRead，否则 HttpClient 会等整个 body 下载完
            httpResponse = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
        }
        catch (Exception ex)
        {
            PostToMainThread(() =>
                onError?.Invoke($"请求失败: {ex.Message}"));
            return;
        }

        if (!httpResponse.IsSuccessStatusCode)
        {
            PostToMainThread(() =>
                onError?.Invoke($"HTTP 错误: {httpResponse.StatusCode}"));
            return;
        }

        // 逐行读取 chunked 流
        var fullTextBuilder = new StringBuilder();

        try
        {
            using var stream = await httpResponse.Content.ReadAsStreamAsync();
            using var reader = new System.IO.StreamReader(stream, Encoding.UTF8);

            while (!reader.EndOfStream)
            {
                if (cancellationToken.IsCancellationRequested) break;

                string line = await reader.ReadLineAsync();

                // 跳过空行
                if (string.IsNullOrWhiteSpace(line)) continue;

                // 解析当前 chunk
                OllamaChatChunk chunk;
                try
                {
                    chunk = JsonUtility.FromJson<OllamaChatChunk>(line);
                }
                catch
                {
                    // 某些行可能不是合法 JSON（如心跳行），直接跳过
                    continue;
                }

                if (chunk == null) continue;

                string delta = chunk.message?.content;
                if (!string.IsNullOrEmpty(delta))
                {
                    fullTextBuilder.Append(delta);

                    // 切回主线程触发 UI 更新
                    // 注意：这里用局部变量捕获 delta，避免闭包引用问题
                    string capturedDelta = delta;
                    PostToMainThread(() => onChunk?.Invoke(capturedDelta));
                }

                // done:true 表示这是最后一个 chunk
                if (chunk.done)
                {
                    string fullText = fullTextBuilder.ToString();
                    PostToMainThread(() => onComplete?.Invoke(fullText));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            PostToMainThread(() =>
                onError?.Invoke($"流式读取失败: {ex.Message}"));
        }
    }

    // ─────────────────────────────────────────────
    //  工具方法
    // ─────────────────────────────────────────────

    /// <summary>
    /// 将回调 Post 到 Unity 主线程
    /// </summary>
    private void PostToMainThread(Action action)
    {
        if (_mainThreadContext != null)
            _mainThreadContext.Post(_ => action(), null);
        else
            action(); // 万一上下文未捕获，直接执行（编辑器模式保底）
    }

    /// <summary>
    /// 构建请求 JSON
    /// JsonUtility 不支持直接序列化 List<T>，
    /// 所以用包装类序列化，再手动拼接 messages 数组
    /// </summary>
    private string BuildPayload(List<OllamaMessage> messages, string model, bool stream)
    {
        // Unity 的 JsonUtility 对复杂嵌套结构支持有限
        // 这里手动拼接 JSON，保证可靠性
        var sb = new StringBuilder();
        sb.Append("{");
        sb.Append($"\"model\":\"{model}\",");
        sb.Append($"\"stream\":{(stream ? "true" : "false")},");
        sb.Append("\"messages\":[");

        for (int i = 0; i < messages.Count; i++)
        {
            var msg = messages[i];
            // 对 content 做转义，防止特殊字符破坏 JSON
            string escapedContent = EscapeJson(msg.content);
            sb.Append($"{{\"role\":\"{msg.role}\",\"content\":\"{escapedContent}\"}}");
            if (i < messages.Count - 1) sb.Append(",");
        }

        sb.Append("]}");
        return sb.ToString();
    }

    /// <summary>
    /// 对 JSON 字符串值中的特殊字符做转义
    /// </summary>
    private string EscapeJson(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r")
            .Replace("\t", "\\t");
    }
}