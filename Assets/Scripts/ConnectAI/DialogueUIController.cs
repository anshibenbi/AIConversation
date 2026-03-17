using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DialogueUIController : MonoBehaviour
{
    [Header("UI 组件")]
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private TextMeshProUGUI npcNameText;
    [SerializeField] private TextMeshProUGUI dialogueText;
    [SerializeField] private ScrollRect dialogueScrollRect;
    [SerializeField] private GameObject thinkingIndicator;
    [SerializeField] private TMP_InputField inputField;
    [SerializeField] private Button sendButton;

    [Header("打字机配置")]
    [SerializeField] private float typewriterInterval = 0.03f;

    [Header("NPC 引用")]
    [SerializeField] private NPCController npcController;

    // ── 私有状态 ──────────────────────────────────
    private Coroutine _typewriterCoroutine;
    private StringBuilder _streamBuffer = new();
    private string _textBeforeStream = "";  // 流式开始前的全部已有文字
    private bool showState;

    // ─────────────────────────────────────────────
    //  生命周期
    // ─────────────────────────────────────────────

    private void Awake()
    {
        sendButton.onClick.AddListener(OnSendClicked);
        inputField.onSubmit.AddListener(_ => OnSendClicked());

        // ★ 直接在代码里把事件绑好，不需要 Inspector 连线
        npcController.OnThinkingStart.AddListener(ShowThinking);
        npcController.OnChunkReceived.AddListener(AppendChunk);
        npcController.OnResponseComplete.AddListener(OnResponseDone);
        npcController.OnError.AddListener(ShowError);
        npcController.OnResponseEnd.AddListener(UnlockInput);

        dialoguePanel.SetActive(true);
        thinkingIndicator.SetActive(true);
    }

    private void OnDestroy()
    {
        sendButton.onClick.RemoveAllListeners();
        inputField.onSubmit.RemoveAllListeners();

        // ★ 销毁时也要解绑，防止内存泄漏
        npcController.OnThinkingStart.RemoveListener(ShowThinking);
        npcController.OnChunkReceived.RemoveListener(AppendChunk);
        npcController.OnResponseComplete.RemoveListener(OnResponseDone);
        npcController.OnError.RemoveListener(ShowError);
        npcController.OnResponseEnd.RemoveListener(UnlockInput);
    }

    // ─────────────────────────────────────────────
    //  面板开关
    // ─────────────────────────────────────────────

    public void OpenDialogue()
    {
        if (npcController == null)
        {
            Debug.LogError("[DialogueUI] 未绑定 NPCController");
            return;
        }

        npcNameText.text = npcController.NpcName;
        dialogueText.text = "";
        _streamBuffer.Clear();
        _textBeforeStream = "";

        dialoguePanel.SetActive(true);
        UnlockInput();
    }

    public void CloseDialogue()
    {
        npcController?.CancelCurrentRequest();
        StopTypewriter();
        dialoguePanel.SetActive(false);
    }

    // ─────────────────────────────────────────────
    //  NPCController 事件回调
    // ─────────────────────────────────────────────

    /// <summary>
    /// OnThinkingStart → 锁定输入，写上 NPC 名字前缀，记录当前文字快照
    /// </summary>
    public void ShowThinking()
    {
        StopTypewriter();
        _streamBuffer.Clear();

        thinkingIndicator.SetActive(true);
        LockInput();

        // 写上 NPC 名字作为回复的起始行
        AppendLine($"<color=#FFD700>{npcController.NpcName}：</color>");

        // ★ 关键：记录此刻的文字内容，流式 chunk 会在这个基础上追加
        _textBeforeStream = dialogueText.text;
    }

    /// <summary>
    /// OnChunkReceived → 在已有文字后面追加 delta，不覆盖玩家消息
    /// </summary>
    public void AppendChunk(string delta)
    {
        thinkingIndicator.SetActive(false);

        _streamBuffer.Append(delta);

        // ★ 关键：_textBeforeStream（含玩家消息 + NPC名字前缀）+ 新增流式内容
        dialogueText.text = _textBeforeStream + _streamBuffer.ToString();

        ScrollToBottom();
    }

    /// <summary>
    /// OnResponseComplete → 流式收尾 / 非流式打字机
    /// </summary>
    public void OnResponseDone(string fullText)
    {
        thinkingIndicator.SetActive(false);

        if (_streamBuffer.Length > 0)
        {
            // 流式：确保最终文字与 fullText 完全一致（防止末尾差异）
            dialogueText.text = _textBeforeStream + fullText;
            _streamBuffer.Clear();
            _textBeforeStream = "";
            ScrollToBottom();
        }
        else
        {
            // 非流式：先写 NPC 名字前缀，再打字机
            // ShowThinking 已经写过前缀，这里直接打字机追加内容
            StopTypewriter();
            _typewriterCoroutine = StartCoroutine(TypewriterRoutine(fullText));
        }
    }

    /// <summary>
    /// OnError → 显示红色错误提示
    /// </summary>
    public void ShowError(string error)
    {
        thinkingIndicator.SetActive(false);
        StopTypewriter();
        _streamBuffer.Clear();
        _textBeforeStream = "";

        AppendLine($"<color=#FF6B6B>[错误] {error}</color>");
    }

    /// <summary>
    /// OnResponseEnd → 解锁输入框
    /// </summary>
    public void UnlockInput()
    {
        inputField.interactable = true;
        sendButton.interactable = true;
        inputField.Select();
        inputField.ActivateInputField();
    }

    // ─────────────────────────────────────────────
    //  发送逻辑
    // ─────────────────────────────────────────────

    private void OnSendClicked()
    {
        string input = inputField.text.Trim();
        if (string.IsNullOrEmpty(input)) return;
        if (npcController.IsWaiting) return;

        // 显示玩家输入（蓝色）
        AppendLine($"<color=#A8D8EA>你：{input}</color>");
        //清空玩家输入
        inputField.text = "";
        npcController.SendMessage(input);
    }

    // ─────────────────────────────────────────────
    //  打字机（非流式专用）
    // ─────────────────────────────────────────────

    private IEnumerator TypewriterRoutine(string fullText)
    {
        // ShowThinking 已写了 "NPC名：" 前缀，打字机在这之后追加
        string existingText = dialogueText.text;
        string current = "";

        foreach (char c in fullText)
        {
            current += c;
            dialogueText.text = existingText + current;
            ScrollToBottom();
            yield return new WaitForSeconds(typewriterInterval);
        }

        _typewriterCoroutine = null;
    }

    private void StopTypewriter()
    {
        if (_typewriterCoroutine == null) return;
        StopCoroutine(_typewriterCoroutine);
        _typewriterCoroutine = null;
    }

    // ─────────────────────────────────────────────
    //  工具方法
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

    private void ScrollToBottom()
    {
        Canvas.ForceUpdateCanvases();
        dialogueScrollRect.normalizedPosition = new Vector2(0, 0);
    }
}