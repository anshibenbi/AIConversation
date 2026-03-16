using System.Collections.Generic;
using System.Threading;
using UnityEngine;

/// <summary>
/// OllamaManager 连通性测试脚本
/// 挂到场景任意物体上，运行后：
///   按 1 → 测试非流式
///   按 2 → 测试流式
///   按 3 → 取消当前流式请求
/// </summary>
public class OllamaManagerTest : MonoBehaviour
{
    [Header("测试配置")]
    [SerializeField] private string testPrompt = "用一句话介绍你自己。";

    // 用于取消流式请求
    private CancellationTokenSource _streamCts;

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1))
            TestNonStream();

        if (Input.GetKeyDown(KeyCode.Alpha2))
            TestStream();

        if (Input.GetKeyDown(KeyCode.Alpha3))
            CancelStream();
    }

    // ─────────────────────────────────────────────
    //  测试一：非流式
    // ─────────────────────────────────────────────
    private async void TestNonStream()
    {
        Debug.Log("━━━ [非流式] 开始请求 ━━━");

        var messages = new List<OllamaMessage>
        {
            new OllamaMessage("system", "你是一个简洁的助手，回答不超过两句话。"),
            new OllamaMessage("user",   testPrompt)
        };

        string result = await OllamaManager.Instance.ChatAsync(messages);

        if (result != null)
            Debug.Log($"[非流式] 完整回复：{result}");
        else
            Debug.LogError("[非流式] 请求失败，请检查 Ollama 是否已启动");
    }

    // ─────────────────────────────────────────────
    //  测试二：流式
    // ─────────────────────────────────────────────
    private void TestStream()
    {
        // 如果有上一次未结束的流，先取消
        _streamCts?.Cancel();
        _streamCts = new CancellationTokenSource();

        Debug.Log("━━━ [流式] 开始请求 ━━━");

        var messages = new List<OllamaMessage>
        {
            new OllamaMessage("system", "你是一个简洁的助手，回答不超过两句话。"),
            new OllamaMessage("user",   testPrompt)
        };

        // 不用 await，让它在后台跑，回调会切回主线程
        _ = OllamaManager.Instance.ChatStreamAsync(
            messages,
            onChunk: delta =>
            {
                // 每收到一小段就打印，End 不换行，模拟逐字输出效果
                Debug.Log($"[流式 chunk] '{delta}'");
            },
            onComplete: fullText =>
            {
                Debug.Log($"━━━ [流式] 结束，完整文本：\n{fullText}");
            },
            onError: err =>
            {
                Debug.LogError($"[流式] 错误：{err}");
            },
            cancellationToken: _streamCts.Token
        );
    }

    // ─────────────────────────────────────────────
    //  测试三：中途取消流式
    // ─────────────────────────────────────────────
    private void CancelStream()
    {
        if (_streamCts == null || _streamCts.IsCancellationRequested)
        {
            Debug.Log("[取消] 当前没有进行中的流式请求");
            return;
        }

        _streamCts.Cancel();
        Debug.Log("[取消] 已发送取消信号");
    }

    private void OnDestroy()
    {
        _streamCts?.Cancel();
        _streamCts?.Dispose();
    }
}