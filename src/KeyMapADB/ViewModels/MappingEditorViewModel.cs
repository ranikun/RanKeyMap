using System.Globalization;
using KeyMapADB.Core;

namespace KeyMapADB.ViewModels;

public sealed class MappingEditorViewModel : ObservableObject
{
    private string _name = string.Empty;
    private int _virtualKey;
    private string _xText = "0";
    private string _yText = "0";
    private string _countText = "1";
    private string _intervalText = "100";
    private bool _enabled = true;
    private bool _isCapturing;
    private bool _isNew = true;
    private string _editingId = string.Empty;
    private string _validationError = string.Empty;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public int VirtualKey
    {
        get => _virtualKey;
        set
        {
            if (SetProperty(ref _virtualKey, value))
            {
                OnPropertyChanged(nameof(KeyDisplay));
                OnPropertyChanged(nameof(HasKey));
            }
        }
    }

    public string KeyDisplay => KeyNames.Get(VirtualKey);
    public bool HasKey => KeyNames.IsBindable(VirtualKey);
    public string XText { get => _xText; set => SetProperty(ref _xText, value); }
    public string YText { get => _yText; set => SetProperty(ref _yText, value); }
    public string CountText { get => _countText; set => SetProperty(ref _countText, value); }
    public string IntervalText { get => _intervalText; set => SetProperty(ref _intervalText, value); }
    public bool Enabled { get => _enabled; set => SetProperty(ref _enabled, value); }
    public bool IsCapturing { get => _isCapturing; set => SetProperty(ref _isCapturing, value); }
    public bool IsNew { get => _isNew; set { if (SetProperty(ref _isNew, value)) { OnPropertyChanged(nameof(HeaderText)); OnPropertyChanged(nameof(SaveButtonText)); } } }
    public string EditingId { get => _editingId; set => SetProperty(ref _editingId, value); }
    public string ValidationError { get => _validationError; set { if (SetProperty(ref _validationError, value)) { OnPropertyChanged(nameof(HasValidationError)); } } }
    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);
    public string HeaderText => IsNew ? "新建映射" : "编辑映射";
    public string SaveButtonText => IsNew ? "添加映射" : "保存修改";

    public void LoadNew(MappingProfile? profile)
    {
        IsNew = true;
        EditingId = string.Empty;
        VirtualKey = 0;
        var index = (profile?.Mappings.Count ?? 0) + 1;
        Name = $"映射 {index}";
        XText = "0";
        YText = "0";
        CountText = "1";
        IntervalText = "100";
        Enabled = true;
        ValidationError = string.Empty;
    }

    public void Load(MappingItem mapping)
    {
        IsNew = false;
        EditingId = mapping.Id;
        Name = mapping.Name;
        VirtualKey = mapping.VirtualKey;
        XText = mapping.X.ToString(CultureInfo.InvariantCulture);
        YText = mapping.Y.ToString(CultureInfo.InvariantCulture);
        CountText = mapping.Count.ToString(CultureInfo.InvariantCulture);
        IntervalText = mapping.IntervalMs.ToString(CultureInfo.InvariantCulture);
        Enabled = mapping.Enabled;
        ValidationError = string.Empty;
    }

    public void SetCoordinate(int x, int y)
    {
        XText = x.ToString(CultureInfo.InvariantCulture);
        YText = y.ToString(CultureInfo.InvariantCulture);
        ValidationError = string.Empty;
    }

    public void SetKey(int virtualKey)
    {
        VirtualKey = virtualKey;
        ValidationError = string.Empty;
    }

    public bool TryBuild(MappingProfile profile, int? screenWidth, int? screenHeight, out MappingItem? mapping)
    {
        mapping = null;
        ValidationError = string.Empty;

        var name = Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            ValidationError = "请填写映射名称。";
            return false;
        }

        if (name.Length > 40)
        {
            ValidationError = "映射名称不能超过 40 个字符。";
            return false;
        }

        if (!KeyNames.IsBindable(VirtualKey))
        {
            ValidationError = "请先捕获一个可用的键盘按键（不支持修饰键和 Esc）。";
            return false;
        }

        var duplicate = profile.Mappings.FirstOrDefault(m =>
            m.Id != EditingId && m.VirtualKey == VirtualKey && m.Enabled);
        if (duplicate is not null)
        {
            ValidationError = $"按键 {KeyNames.Get(VirtualKey)} 已被“{duplicate.Name}”使用。";
            return false;
        }

        if (!int.TryParse(XText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) || x < 0)
        {
            ValidationError = "X 坐标必须是非负整数。";
            return false;
        }

        if (!int.TryParse(YText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) || y < 0)
        {
            ValidationError = "Y 坐标必须是非负整数。";
            return false;
        }

        if (screenWidth is > 0 && x >= screenWidth)
        {
            ValidationError = $"X 坐标超出屏幕宽度（0–{screenWidth - 1}）。";
            return false;
        }

        if (screenHeight is > 0 && y >= screenHeight)
        {
            ValidationError = $"Y 坐标超出屏幕高度（0–{screenHeight - 1}）。";
            return false;
        }

        if (!int.TryParse(CountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count is < 1 or > 100)
        {
            ValidationError = "触发次数必须在 1–100 之间。";
            return false;
        }

        if (!int.TryParse(IntervalText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) || interval is < 0 or > 60_000)
        {
            ValidationError = "触发间隔必须在 0–60000 ms 之间。";
            return false;
        }

        mapping = new MappingItem
        {
            Id = IsNew ? Guid.NewGuid().ToString("N") : EditingId,
            Name = name,
            VirtualKey = VirtualKey,
            X = x,
            Y = y,
            Count = count,
            IntervalMs = interval,
            Enabled = Enabled
        };
        return true;
    }
}