using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LockVault.Contracts;
using LockVault.Contracts.Crypto;
using LockVault.Contracts.Services;

namespace LockVault.UI.ViewModels;

public partial class VaultNoteViewModel : ObservableObject
{
    private readonly IVaultNoteService _noteService;
    private readonly ISessionService _session;

    [ObservableProperty] private ObservableCollection<VaultNoteDto> _notes = new();
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private VaultNoteDto? _selectedNote;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private string _editContent = string.Empty;
    [ObservableProperty] private LvContentType _editType = LvContentType.Text;
    [ObservableProperty] private int _editTypeIndex;

    /// <summary>新建编辑器是否可见（新建模式）</summary>
    [ObservableProperty] private bool _isNewEditorVisible;
    /// <summary>笔记查看/编辑面板是否可见（查看/编辑模式）</summary>
    [ObservableProperty] private bool _isNoteEditorVisible;
    /// <summary>当前是否处于编辑状态（true = 可编辑，false = 只读查看）</summary>
    [ObservableProperty] private bool _isEditing;

    /// <summary>编辑前的内容快照，用于取消编辑时恢复</summary>
    private string? _contentBeforeEdit;

    /// <summary>
    /// 是否已经加载过列表（用于避免重复加载）
    /// </summary>
    private bool _hasLoadedOnce;

    public bool CanOperate => _session.State == AppState.Running;

    public VaultNoteViewModel(IVaultNoteService noteService, ISessionService session)
    {
        _noteService = noteService;
        _session = session;
    }

    /// <summary>
    /// 页面激活时调用，首次自动加载列表
    /// </summary>
    public async Task ActivateAsync()
    {
        if (!_hasLoadedOnce)
        {
            await LoadAsync();
        }
    }

    partial void OnEditTypeIndexChanged(int value)
    {
        EditType = value switch
        {
            1 => LvContentType.Json,
            2 => LvContentType.Secret,
            _ => LvContentType.Text,
        };
    }

    /// <summary>
    /// 选中条目时：退出新建模式，解密内容并进入查看模式
    /// </summary>
    partial void OnSelectedNoteChanged(VaultNoteDto? value)
    {
        // 退出新建模式
        IsNewEditorVisible = false;

        if (value == null)
        {
            IsNoteEditorVisible = false;
            IsEditing = false;
            EditContent = string.Empty;
            return;
        }

        // 进入查看模式，异步解密
        IsEditing = false;
        IsNoteEditorVisible = true;
        EditContent = "正在解密...";
        _ = DecryptAndShowAsync(value);
    }

    private async Task DecryptAndShowAsync(VaultNoteDto note)
    {
        if (!CanOperate) return;
        var result = await _noteService.DecryptContentAsync(note.Id);
        EditContent = result.IsSuccess ? result.EnsureSuccess() : "[解密失败]";
    }

    // ── 查看模式命令 ──

    /// <summary>
    /// 开始编辑：切换为可编辑状态，保存内容快照
    /// </summary>
    [RelayCommand]
    private void StartEdit()
    {
        _contentBeforeEdit = EditContent;
        IsEditing = true;
    }

    /// <summary>
    /// 关闭查看面板
    /// </summary>
    [RelayCommand]
    private void CancelView()
    {
        SelectedNote = null;
    }

    // ── 编辑模式命令 ──

    /// <summary>
    /// 取消编辑：恢复内容快照，回到只读查看
    /// </summary>
    [RelayCommand]
    private void CancelEdit()
    {
        if (_contentBeforeEdit != null && SelectedNote != null)
            EditContent = _contentBeforeEdit;
        _contentBeforeEdit = null;
        IsEditing = false;
    }

    /// <summary>
    /// 保存编辑：将修改后的内容保存到当前选中的笔记
    /// </summary>
    [RelayCommand]
    private async Task SaveEditAsync()
    {
        if (!CanOperate || SelectedNote == null) return;

        var result = await _noteService.UpdateAsync(
            SelectedNote.Id, null, EditContent, null);
        if (!result.IsSuccess)
            return;

        _contentBeforeEdit = null;
        IsEditing = false;
        var selectedId = SelectedNote.Id;
        await LoadAsync();

        // 重新选中该笔记以刷新列表显示
        var match = Notes.FirstOrDefault(n => n.Id == selectedId);
        if (match != null)
            SelectedNote = match;
    }

    // ── 新建模式命令 ──

    /// <summary>
    /// 新建笔记：清除选中，打开新建编辑器
    /// </summary>
    [RelayCommand]
    private void New()
    {
        if (!CanOperate) return;

        SelectedNote = null;
        EditName = string.Empty;
        EditContent = string.Empty;
        EditType = LvContentType.Text;
        EditTypeIndex = 0;
        IsNewEditorVisible = true;
    }

    /// <summary>
    /// 取消新建
    /// </summary>
    [RelayCommand]
    private void CancelNew()
    {
        IsNewEditorVisible = false;
    }

    /// <summary>
    /// 保存新建笔记
    /// </summary>
    [RelayCommand]
    private async Task SaveNewAsync()
    {
        if (!CanOperate) return;
        if (string.IsNullOrWhiteSpace(EditName)) return;

        var result = await _noteService.CreateAsync(EditName, EditContent, EditType);
        if (!result.IsSuccess)
            return;

        var newlyCreated = result.EnsureSuccess();
        IsNewEditorVisible = false;

        await LoadAsync();

        // 自动选中新建笔记
        var match = Notes.FirstOrDefault(n => n.Id == newlyCreated.Id);
        if (match != null)
            SelectedNote = match;
    }

    // ── 列表命令 ──

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (!CanOperate) return;
        var result = await _noteService.ListAsync(
            string.IsNullOrWhiteSpace(SearchText) ? null : SearchText);
        if (result.IsSuccess)
        {
            Notes = new ObservableCollection<VaultNoteDto>(result.EnsureSuccess());
            _hasLoadedOnce = true;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(VaultNoteDto? note)
    {
        if (!CanOperate || note == null) return;

        // 如果删除的是当前查看/编辑的笔记，先关闭面板
        if (SelectedNote?.Id == note.Id)
        {
            IsNoteEditorVisible = false;
            IsEditing = false;
            SelectedNote = null;
        }

        await _noteService.DeleteAsync(note.Id);
        await LoadAsync();
    }
}
