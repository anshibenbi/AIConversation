using System.Threading;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 挂在每个 NPC GameObject 上
/// 负责：持有对话历史、调用 OllamaManager、向外暴露事件
/// </summary>
public class NPCController : MonoBehaviour
{
    // ─────────────────────────────────────────────
    //  Inspector 配置
    // ─────────────────────────────────────────────

    [Header("NPC 身份")]
    [Tooltip("NPC 显示名称，用于 UI 展示")]
    [SerializeField] private string npcName = "村民";

    [Multiline(4)]
    [Tooltip("NPC 人设 Prompt，定义性格、背景、说话风格")]
    [SerializeField] private string systemPrompt = "你是一个友善的村民，说话朴实，回答简短。";

    [Header("对话历史配置")]
    [Tooltip("最多保留多少轮对话历史")]
    [SerializeField] private int maxTurns = 10;

    [Header("响应模式")]
    [SerializeField] private ResponseMode responseMode = ResponseMode.NonStream;

    // ─────────────────────────────────────────────
    //  事件：供 DialogueUIController 监听
    // ─────────────────────────────────────────────

    [Header("事件")]
    [Tooltip("开始等待 Ollama 响应时触发（可用于显示「思考中...」）")]
    public UnityEvent OnThinkingStart;

    [Tooltip("流式模式：每收到一个 delta 片段时触发")]
    public UnityEvent<string> OnChunkReceived;

    [Tooltip("收到完整回复时触发（流式和非流式都会触发）")]
    public UnityEvent<string> OnResponseComplete;

    [Tooltip("发生错误时触发")]
    public UnityEvent<string> OnError;

    [Tooltip("响应结束（无论成功失败）时触发（可用于解锁输入框）")]
    public UnityEvent OnResponseEnd;

    // ─────────────────────────────────────────────
    //  私有状态
    // ─────────────────────────────────────────────

    private ChatHistory _chatHistory;
    private CancellationTokenSource _cts;
    private bool _isWaiting;   // 防止重复发送

    // ─────────────────────────────────────────────
    //  公开属性
    // ─────────────────────────────────────────────

    public string NpcName => npcName;
    public bool IsWaiting => _isWaiting;

    // ─────────────────────────────────────────────
    //  生命周期
    // ─────────────────────────────────────────────

    private void Awake()
    {
        _chatHistory = new ChatHistory(systemPrompt, maxTurns);
    }

    private void OnDestroy()
    {
        CancelCurrentRequest();
    }

    // ─────────────────────────────────────────────
    //  核心：发送消息
    // ─────────────────────────────────────────────

    /// <summary>
    /// 玩家发送一条消息给这个 NPC
    /// 内部根据 responseMode 自动选择流式/非流式
    /// </summary>
    public new void SendMessage(string userInput)
    {
        // 防止上一条还没回复就再次发送
        if (_isWaiting)
        {
            Debug.LogWarning($"[{npcName}] 正在等待响应，请稍后再发送");
            return;
        }

        if (string.IsNullOrWhiteSpace(userInput)) return;

        // 记录用户消息
        _chatHistory.AddUserMessage(userInput);

        // 准备新的 CancellationToken
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        SetWaiting(true);
        OnThinkingStart?.Invoke();

        if (responseMode == ResponseMode.Stream)
            SendStream(_cts.Token);
        else
            SendNonStream(_cts.Token);
    }

    /// <summary>
    /// 中途取消当前请求（玩家关闭对话框时调用）
    /// </summary>
    public void CancelCurrentRequest()
    {
        if (_cts == null || _cts.IsCancellationRequested) return;
        _cts.Cancel();
        Debug.Log($"[{npcName}] 请求已取消");
    }

    /// <summary>
    /// 重置对话历史（玩家离开 NPC 后调用）
    /// </summary>
    public void ResetHistory()
    {
        CancelCurrentRequest();
        _chatHistory.Clear();
        Debug.Log($"[{npcName}] 对话历史已重置");
    }

    // ─────────────────────────────────────────────
    //  私有：非流式请求
    // ─────────────────────────────────────────────

    private async void SendNonStream(CancellationToken ct)
    {
        string result = await OllamaManager.Instance.ChatAsync(
            _chatHistory.GetMessages(),
            cancellationToken: ct
        );

        // 请求被取消，不处理结果
        if (ct.IsCancellationRequested)
        {
            SetWaiting(false);
            OnResponseEnd?.Invoke();
            return;
        }

        if (result != null)
        {
            _chatHistory.AddAssistantMessage(result);
            OnResponseComplete?.Invoke(result);
        }
        else
        {
            // 发生错误：把刚才加入的 user 消息也移除，保持历史一致性
            RollbackLastUserMessage();
            OnError?.Invoke("请求失败，请检查 Ollama 是否正常运行");
        }

        SetWaiting(false);
        OnResponseEnd?.Invoke();
    }

    // ─────────────────────────────────────────────
    //  私有：流式请求
    // ─────────────────────────────────────────────

    private void SendStream(CancellationToken ct)
    {
        _ = OllamaManager.Instance.ChatStreamAsync(
            _chatHistory.GetMessages(),
            onChunk: delta =>
            {
                OnChunkReceived?.Invoke(delta);
            },
            onComplete: fullText =>
            {
                _chatHistory.AddAssistantMessage(fullText);
                OnResponseComplete?.Invoke(fullText);
                SetWaiting(false);
                OnResponseEnd?.Invoke();
            },
            onError: err =>
            {
                RollbackLastUserMessage();
                OnError?.Invoke(err);
                SetWaiting(false);
                OnResponseEnd?.Invoke();
            },
            cancellationToken: ct
        );
    }

    // ─────────────────────────────────────────────
    //  工具方法
    // ─────────────────────────────────────────────

    private void SetWaiting(bool waiting)
    {
        _isWaiting = waiting;
    }

    /// <summary>
    /// 请求失败时回滚最后一条 user 消息
    /// 避免历史里出现没有 assistant 回复的孤立 user 消息
    /// </summary>
    private void RollbackLastUserMessage()
    {
        var messages = _chatHistory.GetMessages();

        // 找到最后一条 user 消息并删除
        // 这里通过重建历史实现（ChatHistory 暂不暴露 Remove，保持封装）
        if (messages.Count > 1 && messages[^1].role == "user")
        {
            // 重新初始化，保留除最后一条外的所有消息
            _chatHistory.Clear();
            for (int i = 1; i < messages.Count - 1; i++)
                if (messages[i].role == "user")
                    _chatHistory.AddUserMessage(messages[i].content);
                else
                    _chatHistory.AddAssistantMessage(messages[i].content);
        }
    }

    public void SetResponseMode(ResponseMode mode)
    {
        responseMode = mode;
    }
}

// ─────────────────────────────────────────────
//  枚举：响应模式
// ─────────────────────────────────────────────

public enum ResponseMode
{
    Stream,     // 流式，逐字输出
    NonStream   // 非流式，等待完整回复
}