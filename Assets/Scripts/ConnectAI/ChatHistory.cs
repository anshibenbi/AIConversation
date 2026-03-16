using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 管理单个 NPC 的对话历史
/// 每个 NPCController 持有一个独立实例
/// </summary>
public class ChatHistory
{
    // ── 配置 ──────────────────────────────────────

    /// <summary>
    /// 保留的最大对话轮数（一轮 = 一条 user + 一条 assistant）
    /// 超出后自动裁剪最早的对话，但 system prompt 永远保留
    /// </summary>
    public int MaxTurns { get; set; }

    // ── 私有数据 ──────────────────────────────────

    private readonly List<OllamaMessage> _messages = new();

    // system prompt 单独缓存，裁剪时不会丢失
    private readonly OllamaMessage _systemMessage;

    // ─────────────────────────────────────────────
    //  构造
    // ─────────────────────────────────────────────

    /// <param name="systemPrompt">NPC 人设描述，如"你是一个古代武士，说话简短有力"</param>
    /// <param name="maxTurns">最多保留多少轮对话历史，默认 10 轮</param>
    public ChatHistory(string systemPrompt, int maxTurns = 10)
    {
        MaxTurns = maxTurns;

        _systemMessage = new OllamaMessage("system", systemPrompt);

        // system 永远是第一条
        _messages.Add(_systemMessage);
    }

    // ─────────────────────────────────────────────
    //  核心操作
    // ─────────────────────────────────────────────

    /// <summary>
    /// 添加一条用户消息（发送给 Ollama 之前调用）
    /// </summary>
    public void AddUserMessage(string content)
    {
        _messages.Add(new OllamaMessage("user", content));
        TrimIfNeeded();
    }

    /// <summary>
    /// 添加一条 assistant 回复（收到 Ollama 响应后调用）
    /// </summary>
    public void AddAssistantMessage(string content)
    {
        _messages.Add(new OllamaMessage("assistant", content));
        // 回复添加后也检查一次，保证下一轮发送前已经是合法长度
        TrimIfNeeded();
    }

    /// <summary>
    /// 获取当前完整消息列表的只读副本，用于构建请求
    /// 返回副本而非引用，防止外部意外修改
    /// </summary>
    public List<OllamaMessage> GetMessages()
    {
        return new List<OllamaMessage>(_messages);
    }

    /// <summary>
    /// 清空所有对话历史，但保留 system prompt
    /// 适用于：玩家离开 NPC 后重置对话
    /// </summary>
    public void Clear()
    {
        _messages.Clear();
        _messages.Add(_systemMessage);
    }

    // ─────────────────────────────────────────────
    //  状态查询
    // ─────────────────────────────────────────────

    /// <summary>
    /// 当前对话轮数（不含 system prompt）
    /// 一轮 = user + assistant 各一条，所以除以 2
    /// </summary>
    public int CurrentTurns => (_messages.Count - 1) / 2;

    /// <summary>
    /// 当前消息总条数（含 system prompt）
    /// </summary>
    public int MessageCount => _messages.Count;

    /// <summary>
    /// 打印当前历史到 Console，调试用
    /// </summary>
    public void DebugPrint()
    {
        Debug.Log($"━━━ ChatHistory ({_messages.Count} 条) ━━━");
        foreach (var msg in _messages)
        {
            string preview = msg.content.Length > 50
                ? msg.content[..50] + "..."
                : msg.content;
            Debug.Log($"  [{msg.role}] {preview}");
        }
    }

    // ─────────────────────────────────────────────
    //  私有：超长裁剪
    // ─────────────────────────────────────────────

    /// <summary>
    /// 裁剪策略：
    /// - 最多保留 MaxTurns 轮对话
    /// - 每轮 = user + assistant 共 2 条
    /// - system prompt（index 0）永远不动
    /// - 从最早的 user 消息开始删，成对删除
    /// </summary>
    private void TrimIfNeeded()
    {
        // 最大允许的消息总条数 = system(1) + MaxTurns 轮 * 2
        int maxMessages = 1 + MaxTurns * 2;

        while (_messages.Count > maxMessages)
        {
            // index 0 是 system，从 index 1 开始删
            // 成对删除：先删 index 1（最早的 user），再删新的 index 1（对应的 assistant）
            if (_messages.Count > 1)
                _messages.RemoveAt(1);
            if (_messages.Count > 1)
                _messages.RemoveAt(1);
        }
    }
}