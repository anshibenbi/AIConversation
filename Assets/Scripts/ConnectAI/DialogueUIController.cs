using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 对话 UI 控制器
/// 负责：打字机效果、状态切换、输入框管理
/// 不持有任何业务逻辑，只响应 NPCController 的事件
/// 
/// 所需 UI 结构（在 Canvas 下搭建）：
/// DialoguePanel
/// ├── NPCNameText        (TMP)  ← NPC 名称
/// ├── DialogueScrollView        ← 带 ScrollRect 的滚动区域
/// │   └── Viewport
/// │       └── DialogueText (TMP) ← 对话内容
/// ├── ThinkingIndicator         ← 「思考中...」动画
/// ├── InputField (TMP)          ← 玩家输入框
/// └── SendButton                ← 发送按钮
/// </summary>
public class DialogueUIController : MonoBehaviour
{
    // ─────────────────────────────────────────────
    //  Inspector 引用
    // ─────────────────────────────────────────────

    [Header("UI 组件")]
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private TextMeshProUGUI npcNameText;
    [SerializeField] private TextMeshProUGUI dialogueText;
    [SerializeField] private ScrollRect dialogueScrollRect;
    [SerializeField] private GameObject thinkingIndicator;
    [SerializeField] private TMP_InputField inputField;
    [SerializeField] private Button sendButton;

    [Header("打字机配置")]
    [Tooltip("非流式模式下，逐字显示的间隔（秒）")]
    [SerializeField] private float typewriterInterval = 0.03f;

    [Header("NPC 引用")]
    [SerializeField] private NPCController npcController;

    // ─────────────────────────────────────────────
    //  私有状态
    // ─────────────────────────────────────────────

    private Coroutine _typewriterCoroutine;
    private bool _isShowingText;

    // 流式模式下，实时拼接收到的所有 delta
    private System.Text.StringBuilder _streamBuffer = new();

    // ─────────────────────────────────────────────
    //  生命周期
    // ─────────────────────────────────────────────

    private void Awake()
    {
        // 按钮事件绑定
        sendButton.onClick.AddListener(OnSendClicked);

        // 输入框回车发送
        inputField.onSubmit.AddListener(_ => OnSendClicked());

        // 初始状态
        dialoguePanel.SetActive(false);
        thinkingIndicator.SetActive(false);
    }

    private void OnDestroy()
    {
        sendButton.onClick.RemoveAllListeners();
        inputField.onSubmit.RemoveAllListeners();
    }

    // ─────────────────────────────────────────────
    //  公开：面板开关
    // ─────────────────────────────────────────────

    /// <summary>
    /// 打开对话框（玩家走近 NPC 时调用）
    /// </summary>
    public void OpenDialogue()
    {
        if (npcController == null)
        {
            Debug.LogError("[DialogueUI] 未绑定 NPCController");
            return;
        }

        // 显示 NPC 名称
        npcNameText.text = npcController.NpcName;

        // 清空上次残留内容
        dialogueText.text = "";
        _streamBuffer.Clear();

        dialoguePanel.SetActive(true);

        // 聚焦输入框
        inputField.Select();
        inputField.ActivateInputField();

        UnlockInput();
    }

    /// <summary>
    /// 关闭对话框（玩家走开或按 ESC 时调用）
    /// </summary>
    public void CloseDialogue()
    {
        // 中断正在进行的请求
        npcController?.CancelCurrentRequest();

        // 停止打字机
        StopTypewriter();

        dialoguePanel.SetActive(false);
    }

    // ─────────────────────────────────────────────
    //  供 NPCController 事件绑定的方法
    // ─────────────────────────────────────────────

    /// <summary>
    /// OnThinkingStart → 显示「思考中」，锁定输入
    /// </summary>
    public void ShowThinking()
    {
        StopTypewriter();
        _streamBuffer.Clear();

        thinkingIndicator.SetActive(true);
        LockInput();

        // 在对话框里追加玩家说的内容（已由 NPCController 记录，这里只做 UI 展示）
        // 实际上 dialogueText 的内容由你自己决定要不要展示历史
        // 这里简单追加一个分隔，让 NPC 回复区域留白
        AppendLine("");
    }

    /// <summary>
    /// OnChunkReceived → 流式逐字追加
    /// </summary>
    public void AppendChunk(string delta)
    {
        thinkingIndicator.SetActive(false);

        _streamBuffer.Append(delta);
        dialogueText.text = _streamBuffer.ToString();

        ScrollToBottom();
    }

    /// <summary>
    /// OnResponseComplete → 非流式时触发打字机；流式时文字已完整，做收尾
    /// </summary>
    public void OnResponseDone(string fullText)
    {
        thinkingIndicator.SetActive(false);

        // 流式模式下文字已经逐字显示完毕，直接确保最终文本一致即可
        if (_streamBuffer.Length > 0)
        {
            // 流式：buffer 已有内容，最终文本以 buffer 为准（防止末尾差异）
            dialogueText.text = _streamBuffer.ToString();
            _streamBuffer.Clear();
        }
        else
        {
            // 非流式：启动打字机效果
            StopTypewriter();
            _typewriterCoroutine = StartCoroutine(TypewriterRoutine(fullText));
        }
    }

    /// <summary>
    /// OnError → 显示错误提示
    /// </summary>
    public void ShowError(string error)
    {
        thinkingIndicator.SetActive(false);
        StopTypewriter();

        AppendLine($"<color=#FF6B6B>[错误] {error}</color>");
    }

    /// <summary>
    /// OnResponseEnd → 解锁输入框
    /// </summary>
    public void UnlockInput()
    {
        _isShowingText = false;
        inputField.interactable = true;
        sendButton.interactable = true;
        inputField.Select();
        inputField.ActivateInputField();
    }

    // ─────────────────────────────────────────────
    //  私有：发送逻辑
    // ─────────────────────────────────────────────

    private void OnSendClicked()
    {
        string input = inputField.text.Trim();
        if (string.IsNullOrEmpty(input)) return;
        if (npcController.IsWaiting) return;

        // 在对话框显示玩家输入
        AppendLine($"<color=#A8D8EA>你：{input}</color>");
        AppendLine("");  // 空行，给 NPC 回复留位置

        // 清空输入框
        inputField.text = "";

        // 交给 NPCController 处理
        npcController.SendMessage(input);
    }

    // ─────────────────────────────────────────────
    //  私有：打字机协程（非流式专用）
    // ─────────────────────────────────────────────

    private IEnumerator TypewriterRoutine(string fullText)
    {
        _isShowingText = true;

        // 记录当前已有的文字，在末尾追加新文字
        string existingText = dialogueText.text;
        string displayText = "";

        foreach (char c in fullText)
        {
            displayText += c;
            dialogueText.text = existingText + displayText;
            ScrollToBottom();
            yield return new WaitForSeconds(typewriterInterval);
        }

        _isShowingText = false;
        _typewriterCoroutine = null;
    }

    private void StopTypewriter()
    {
        if (_typewriterCoroutine != null)
        {
            StopCoroutine(_typewriterCoroutine);
            _typewriterCoroutine = null;
        }
        _isShowingText = false;
    } 

    // ─────────────────────────────────────────────
    //  私有：工具方法
    // ─────────────────────────────────────────────

    private void LockInput()
    {
        inputField.interactable = false;
        sendButton.interactable = false;
    }

    private void AppendLine(string text)
    {
        dialogueText.text += (dialogueText.text.Length > 0 ? "\n" : "") + text;
        ScrollToBottom();
    }

    /// <summary>
    /// 强制 ScrollRect 滚到底部
    /// 需要等一帧 layout 刷新后再设置，否则 normalizedPosition 不准
    /// </summary>
    private void ScrollToBottom()
    {
        // Canvas.ForceUpdateCanvases 确保 layout 已重新计算
        Canvas.ForceUpdateCanvases();
        dialogueScrollRect.normalizedPosition = new Vector2(0, 0);
    }
}