using UnityEngine;

/// <summary>
/// NPCController 链路测试脚本
/// 挂到场景任意物体上即可，不需要 UI
///
/// 按键说明：
///   1 → 非流式发送
///   2 → 流式发送
///   3 → 取消当前请求
///   4 → 重置对话历史
///   5 → 打印当前历史（需在 NPCController 上临时暴露）
/// </summary>
public class NPCControllerTest : MonoBehaviour
{
    [Header("测试目标")]
    [Tooltip("拖入场景中挂有 NPCController 的 NPC 物体")]
    [SerializeField] private NPCController targetNPC;

    [Header("测试文本")]
    [SerializeField] private string messageRound1 = "你好，你是谁？";
    [SerializeField] private string messageRound2 = "你平时都做什么？";
    [SerializeField] private string messageRound3 = "谢谢你告诉我这些。";

    // 记录当前发送轮次，方便多轮测试
    private int _roundIndex = 0;
    private string[] _messages;

    private void Start()
    {
        _messages = new[] { messageRound1, messageRound2, messageRound3 };

        if (targetNPC == null)
        {
            Debug.LogError("[Test] 请在 Inspector 里指定 targetNPC！");
            return;
        }

        // ── 监听 NPCController 的所有事件 ──────────
        targetNPC.OnThinkingStart.AddListener(OnThinkingStart);
        targetNPC.OnChunkReceived.AddListener(OnChunkReceived);
        targetNPC.OnResponseComplete.AddListener(OnResponseComplete);
        targetNPC.OnError.AddListener(OnError);
        targetNPC.OnResponseEnd.AddListener(OnResponseEnd);

        Debug.Log("━━━ NPCController 测试就绪 ━━━");
        Debug.Log("  1 → 非流式发送下一轮消息");
        Debug.Log("  2 → 流式发送下一轮消息");
        Debug.Log("  3 → 取消当前请求");
        Debug.Log("  4 → 重置对话历史");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1))
            SendNextRound(ResponseMode.NonStream);

        if (Input.GetKeyDown(KeyCode.Alpha2))
            SendNextRound(ResponseMode.Stream);

        if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            Debug.Log("[Test] 发送取消信号...");
            targetNPC.CancelCurrentRequest();
        }

        if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            _roundIndex = 0;
            targetNPC.ResetHistory();
            Debug.Log("[Test] 历史已重置，轮次归零");
        }
    }

    // ─────────────────────────────────────────────
    //  发送下一轮消息
    // ─────────────────────────────────────────────

    private void SendNextRound(ResponseMode mode)
    {
        if (targetNPC.IsWaiting)
        {
            Debug.LogWarning("[Test] NPC 正在响应中，请等待...");
            return;
        }

        // 切换响应模式
        // 注意：ResponseMode 在 NPCController 里是 SerializeField
        // 测试时通过反射或直接改 Inspector，这里用一个简单方式：
        // 在 NPCController 上临时暴露一个 SetMode 方法
        targetNPC.SetResponseMode(mode);

        string msg = _messages[_roundIndex % _messages.Length];
        _roundIndex++;

        Debug.Log($"━━━ [第{_roundIndex}轮 / {mode}] 发送：「{msg}」━━━");
        targetNPC.SendMessage(msg);
    }

    // ─────────────────────────────────────────────
    //  事件回调
    // ─────────────────────────────────────────────

    private void OnThinkingStart()
    {
        Debug.Log($"[{targetNPC.NpcName}] ⏳ 开始思考...");
    }

    private void OnChunkReceived(string delta)
    {
        // 流式输出时每个 delta 都会触发
        // 用 Debug.Log 会刷屏，改用 Append 方式打印更直观
        Debug.Log($"[chunk] {delta}");
    }

    private void OnResponseComplete(string fullText)
    {
        Debug.Log($"[{targetNPC.NpcName}] ✅ 完整回复：\n{fullText}");
    }

    private void OnError(string error)
    {
        Debug.LogError($"[{targetNPC.NpcName}] ❌ 错误：{error}");
    }

    private void OnResponseEnd()
    {
        Debug.Log($"[{targetNPC.NpcName}] 🔓 响应结束，输入已解锁");
    }

    private void OnDestroy()
    {
        if (targetNPC == null) return;
        targetNPC.OnThinkingStart.RemoveListener(OnThinkingStart);
        targetNPC.OnChunkReceived.RemoveListener(OnChunkReceived);
        targetNPC.OnResponseComplete.RemoveListener(OnResponseComplete);
        targetNPC.OnError.RemoveListener(OnError);
        targetNPC.OnResponseEnd.RemoveListener(OnResponseEnd);
    }
}