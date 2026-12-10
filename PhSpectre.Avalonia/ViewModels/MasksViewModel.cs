using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Localization;
using PhSpectre.Masking;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public enum MaskKind { Person, Skin, Face, Hair, Clothes, Subject, Area, Radial, Linear, Brush }

public enum MaskCommit { Now, Soon, Live }

public partial class MaskRow(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _hasWarning;
}

public partial class ComponentRow(int index) : ObservableObject
{
    public int Index { get; } = index;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _operation = "+";
    [ObservableProperty] private string _operationName = "";
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInverted;
    [ObservableProperty] private bool _hasWarning;
    public bool CanChangeOperation => Index > 0;
}

public sealed record BrushDraft(IReadOnlyList<(float X, float Y)> Points, float Size, float Feather, float Flow, bool Erase);

public partial class MasksViewModel(ProcessViewModel owner) : ObservableObject
{
    private Guid? _selected;
    private int _component;
    private List<(float X, float Y)>? _stroke;
    private bool _strokeErases;
    private (MaskHandle Handle, MaskComponent Start, (double U, double V) From)? _drag;

    private double _brushSize = 30, _brushFeather = 50, _brushFlow = 100;
    private int _brushMode;

    public ProcessViewModel Owner { get; } = owner;
    public MaskSet? Value { get; private set; }
    public ObservableCollection<MaskRow> Rows { get; } = [];
    public ObservableCollection<ComponentRow> Components { get; } = [];

    private IReadOnlyList<PhotoMask> Items => Value?.Items ?? [];
    public PhotoMask? Selected => Items.FirstOrDefault(m => m.Id == _selected);
    public MaskComponent? SelectedComponent => Selected is { } m && _component < m.Components.Count ? m.Components[_component] : null;

    public bool HasMasks => Items.Count > 0;
    public bool HasSelection => Selected != null;
    public bool CanAddMask => Items.Count < MaskSet.MaxMasks;
    public bool CanAddComponent => Selected is { } m && m.Components.Count < PhotoMask.MaxComponents;

    public static string NameOf(MaskKind kind) => kind switch
    {
        MaskKind.Person => Loc.T("mask::Person"), MaskKind.Skin => Loc.T("mask::Skin"),
        MaskKind.Face => Loc.T("mask::Face"), MaskKind.Hair => Loc.T("mask::Hair"), MaskKind.Clothes => Loc.T("mask::Clothes"), MaskKind.Subject => Loc.T("mask::Main subject"),
        MaskKind.Area => Loc.T("mask::Subject in area"), MaskKind.Radial => Loc.T("mask::Radial"), MaskKind.Linear => Loc.T("mask::Linear"),
        _ => Loc.T("mask::Brush")
    };

    public static bool IsAvailable(MaskKind kind) => kind switch
    {
        MaskKind.Person or MaskKind.Skin or MaskKind.Face or MaskKind.Hair or MaskKind.Clothes => SkinRetouch.IsAvailable,
        MaskKind.Subject or MaskKind.Area => SubjectSegmentation.Current != null,
        _ => true
    };

    private static MaskKind KindOf(MaskComponent component) => component switch
    {
        PersonComponent { Parts: PersonParts.Hair } => MaskKind.Hair, PersonComponent { Parts: PersonParts.Clothes } => MaskKind.Clothes,
        SkinComponent { Parts: SkinParts.Face } => MaskKind.Face,
        PersonComponent => MaskKind.Person, SkinComponent => MaskKind.Skin, SubjectComponent => MaskKind.Subject,
        AreaComponent => MaskKind.Area, RadialComponent => MaskKind.Radial, LinearComponent => MaskKind.Linear, _ => MaskKind.Brush
    };

    public void Load(MaskSet? set)
    {
        _stroke = null;
        _drag = null;
        Value = MaskSet.Normalize(set);
        if (Selected == null)
        {
            _selected = Items.FirstOrDefault()?.Id;
            _component = 0;
        }
        if (SelectedComponent == null) _component = 0;
        if (Value == null) Compact = false;
        Refresh();
    }

    public void ForgetSelection()
    {
        _selected = null;
        _component = 0;
        Compact = false;
    }

    public void Refresh()
    {
        Sync(Rows, Items.Count, i => new MaskRow(Items[i].Id), (row, i) => row.Id == Items[i].Id);
        for (int i = 0; i < Rows.Count; i++)
        {
            var mask = Items[i];
            Rows[i].Title = mask.Name;
            Rows[i].Enabled = mask.Enabled;
            Rows[i].IsSelected = mask.Id == _selected;
            Rows[i].HasWarning = mask.Components.Any(c => Owner.StatusOf(c) == AiStatus.Unavailable);
        }
        var components = Selected?.Components ?? [];
        Sync(Components, components.Count, i => new ComponentRow(i), (row, i) => row.Index == i);
        for (int i = 0; i < Components.Count; i++)
        {
            var component = components[i];
            var row = Components[i];
            row.Title = NameOf(KindOf(component));
            row.Operation = component.Op switch { MaskOp.Subtract => "−", MaskOp.Intersect => "∩", _ => "+" };
            row.OperationName = component.Op switch
            {
                MaskOp.Subtract => Loc.T("Subtract"), MaskOp.Intersect => Loc.T("Intersect"), _ => Loc.T("Add")
            };
            row.IsSelected = i == _component;
            row.IsInverted = component.Invert;
            row.HasWarning = Owner.StatusOf(component) is AiStatus.Unavailable or AiStatus.NotFound;
        }
        OnPropertyChanged(string.Empty);
    }

    private static void Sync<T>(ObservableCollection<T> rows, int count, Func<int, T> make, Func<T, int, bool> same)
    {
        for (int i = 0; i < count; i++)
        {
            if (i == rows.Count) rows.Add(make(i));
            else if (!same(rows[i], i)) rows[i] = make(i);
        }
        while (rows.Count > count) rows.RemoveAt(rows.Count - 1);
    }

    private void Set(IReadOnlyList<PhotoMask> masks, MaskCommit commit)
    {
        Value = MaskSet.Normalize(new MaskSet(masks));
        Refresh();
        Owner.MasksChanged(commit);
    }

    private void ChangeSelected(Func<PhotoMask, PhotoMask> change, MaskCommit commit)
    {
        if (Selected is not { } mask) return;
        var next = change(mask).Normalized();
        if (next == mask) return;
        if (commit == MaskCommit.Now) Owner.CommitMasks();
        Set(Items.Select(m => m.Id == mask.Id ? next : m).ToArray(), commit);
    }

    private void ChangeComponent<T>(Func<T, MaskComponent> change, MaskCommit commit) where T : MaskComponent
    {
        int at = _component;
        if (SelectedComponent is not T) return;
        ChangeSelected(m => m with { Components = m.Components.Select((c, i) => i == at && c is T t ? change(t) : c).ToArray() }, commit);
    }

    internal void EditShape(Func<MaskComponent, MaskComponent> change) => ChangeComponent<MaskComponent>(change, MaskCommit.Now);

    private MaskComponent Create(MaskKind kind)
    {
        var (map, crop) = Owner.CropCentre();
        var (cu, cv) = map.ToSource(map.Width / 2.0, map.Height / 2.0);
        switch (kind)
        {
            case MaskKind.Person: return new PersonComponent();
            case MaskKind.Skin: return new SkinComponent();
            case MaskKind.Face: return new SkinComponent { Parts = SkinParts.Face };
            case MaskKind.Hair: return new PersonComponent { Parts = PersonParts.Hair };
            case MaskKind.Clothes: return new PersonComponent { Parts = PersonParts.Clothes };
            case MaskKind.Subject: return new SubjectComponent();
            case MaskKind.Area:
                var (u0, v0) = map.ToSource(map.Width * 0.25, map.Height * 0.25);
                var (u1, v1) = map.ToSource(map.Width * 0.75, map.Height * 0.75);
                return new AreaComponent { Left = (float)u0, Top = (float)v0, Right = (float)u1, Bottom = (float)v1 };
            case MaskKind.Radial:
                return new RadialComponent { Cx = (float)cu, Cy = (float)cv, Rx = crop * 0.3f, Ry = crop * 0.3f };
            case MaskKind.Linear:
                var (a, b) = map.ToSource(map.Width / 2.0, map.Height * 0.2);
                var (c, d) = map.ToSource(map.Width / 2.0, map.Height * 0.6);
                return new LinearComponent { X0 = (float)a, Y0 = (float)b, X1 = (float)c, Y1 = (float)d };
            default: return new BrushComponent();
        }
    }

    public void AddMask(MaskKind kind)
    {
        if (!CanAddMask || !Owner.HasPhoto) return;
        Owner.CommitMasks();
        string name = NameOf(kind);
        for (int n = 2; Items.Any(m => m.Name == name); n++) name = $"{NameOf(kind)} {n}";
        var mask = new PhotoMask
        {
            Name = name, Components = [Create(kind)],
            Softness = kind is MaskKind.Subject or MaskKind.Person or MaskKind.Skin or MaskKind.Face or MaskKind.Hair or MaskKind.Clothes ? DefaultSoftness : 0f
        };
        _selected = mask.Id;
        _component = 0;
        Set([.. Items, mask], MaskCommit.Now);
    }

    public void AddComponent(MaskKind kind, MaskOp op)
    {
        if (!CanAddComponent || Selected is not { } mask) return;
        var component = Create(kind) with { Op = op };
        _component = mask.Components.Count;
        ChangeSelected(m => m with { Components = [.. m.Components, component] }, MaskCommit.Now);
    }

    [RelayCommand]
    private void Select(MaskRow row)
    {
        if (_selected == row.Id) return;
        _selected = row.Id;
        _component = 0;
        Refresh();
        Owner.MaskSelectionChanged();
    }

    [RelayCommand]
    private void SelectComponent(ComponentRow row)
    {
        _component = row.Index;
        Refresh();
        Owner.MaskSelectionChanged();
    }

    [RelayCommand]
    private void ToggleEnabled(MaskRow row)
    {
        Owner.CommitMasks();
        Set(Items.Select(m => m.Id == row.Id ? m with { Enabled = !m.Enabled } : m).ToArray(), MaskCommit.Now);
    }

    [RelayCommand]
    private void Delete(MaskRow row)
    {
        Owner.CommitMasks();
        var left = Items.Where(m => m.Id != row.Id).ToArray();
        if (_selected == row.Id)
        {
            _selected = left.LastOrDefault()?.Id;
            _component = 0;
            Compact = false;
        }
        Set(left, MaskCommit.Now);
    }

    [RelayCommand]
    private void DeleteComponent(ComponentRow row)
    {
        if (Selected is not { } mask) return;
        if (mask.Components.Count <= 1)
        {
            if (Rows.FirstOrDefault(r => r.Id == mask.Id) is { } whole) Delete(whole);
            return;
        }
        _component = Math.Max(0, row.Index <= _component ? _component - 1 : _component);
        ChangeSelected(m => m with { Components = m.Components.Where((_, i) => i != row.Index).ToArray() }, MaskCommit.Now);
    }

    [RelayCommand]
    private void InvertComponent(ComponentRow row) => ChangeSelected(
        m => m with { Components = m.Components.Select((c, i) => i == row.Index ? c with { Invert = !c.Invert } : c).ToArray() },
        MaskCommit.Now);

    [RelayCommand]
    private void CycleOperation(ComponentRow row)
    {
        if (row.Index == 0) return;
        ChangeSelected(m => m with
        {
            Components = m.Components.Select((c, i) => i == row.Index ? c with { Op = (MaskOp)(((int)c.Op + 1) % 3) } : c).ToArray()
        }, MaskCommit.Now);
    }

    [RelayCommand]
    private void ResetAdjust() => ChangeSelected(m => m with { Adjust = new LocalAdjust(), Amount = 1 }, MaskCommit.Now);

    public string Name
    {
        get => Selected?.Name ?? "";
        set { if (value != null) ChangeSelected(m => m with { Name = value }, MaskCommit.Soon); }
    }

    public bool InvertMask
    {
        get => Selected?.Invert ?? false;
        set => ChangeSelected(m => m with { Invert = value }, MaskCommit.Now);
    }

    [ObservableProperty] private bool _showTint = true;
    partial void OnShowTintChanged(bool value) => Owner.MaskSelectionChanged();

    // The phone sheet shrinks to the tool controls while the user works on the photo.
    [ObservableProperty] private bool _compact;

    [RelayCommand] private void Expand() => Compact = false;

    [RelayCommand] private void Collapse() => Compact = true;

    public double Amount
    {
        get => Math.Round((Selected?.Amount ?? 1) * 100);
        set { if (Math.Abs(value - Amount) > 0.01) ChangeSelected(m => m with { Amount = (float)(value / 100) }, MaskCommit.Soon); }
    }

    private const float DefaultSoftness = 15f;

    public double Softness
    {
        get => Math.Round(Selected?.Softness ?? 0);
        set { if (Math.Abs(value - Softness) > 0.01) ChangeSelected(m => m with { Softness = (float)value }, MaskCommit.Soon); }
    }

    private LocalAdjust Local => Selected?.Adjust ?? new LocalAdjust();

    private void Adjust(float current, double value, Func<LocalAdjust, float, LocalAdjust> change)
    {
        if (Math.Abs(current - value) > 0.001) ChangeSelected(m => m with { Adjust = change(m.Adjust, (float)value) }, MaskCommit.Soon);
    }

    public double Exposure { get => Local.Exposure; set => Adjust(Local.Exposure, value, (a, v) => a with { Exposure = v }); }
    public double Contrast { get => Local.Contrast; set => Adjust(Local.Contrast, value, (a, v) => a with { Contrast = v }); }
    public double Highlights { get => Local.Highlights; set => Adjust(Local.Highlights, value, (a, v) => a with { Highlights = v }); }
    public double Shadows { get => Local.Shadows; set => Adjust(Local.Shadows, value, (a, v) => a with { Shadows = v }); }
    public double Whites { get => Local.Whites; set => Adjust(Local.Whites, value, (a, v) => a with { Whites = v }); }
    public double Blacks { get => Local.Blacks; set => Adjust(Local.Blacks, value, (a, v) => a with { Blacks = v }); }
    public double Temperature { get => Local.Temperature; set => Adjust(Local.Temperature, value, (a, v) => a with { Temperature = v }); }
    public double Tint { get => Local.Tint; set => Adjust(Local.Tint, value, (a, v) => a with { Tint = v }); }
    public double Saturation { get => Local.Saturation; set => Adjust(Local.Saturation, value, (a, v) => a with { Saturation = v }); }
    public double Vibrance { get => Local.Vibrance; set => Adjust(Local.Vibrance, value, (a, v) => a with { Vibrance = v }); }
    public double Sharpness { get => Local.Sharpness; set => Adjust(Local.Sharpness, value, (a, v) => a with { Sharpness = v }); }
    public double Clarity { get => Local.Clarity; set => Adjust(Local.Clarity, value, (a, v) => a with { Clarity = v }); }

    public bool IsPerson => SelectedComponent is PersonComponent;
    public bool IsSkin => SelectedComponent is SkinComponent;
    public bool IsArea => SelectedComponent is AreaComponent;
    public bool IsRadial => SelectedComponent is RadialComponent;
    public bool IsLinear => SelectedComponent is LinearComponent;
    public bool IsBrush => SelectedComponent is BrushComponent;

    private bool Part(PersonParts part) => SelectedComponent is PersonComponent p && (p.Parts & part) != 0;

    private void SetPart(PersonParts part, bool on)
    {
        if (Part(part) != on) ChangeComponent<PersonComponent>(p => p with { Parts = on ? p.Parts | part : p.Parts & ~part }, MaskCommit.Now);
    }

    public bool PersonFace { get => Part(PersonParts.FaceSkin); set => SetPart(PersonParts.FaceSkin, value); }
    public bool PersonBody { get => Part(PersonParts.BodySkin); set => SetPart(PersonParts.BodySkin, value); }
    public bool PersonHair { get => Part(PersonParts.Hair); set => SetPart(PersonParts.Hair, value); }
    public bool PersonClothes { get => Part(PersonParts.Clothes); set => SetPart(PersonParts.Clothes, value); }
    public bool PersonOthers { get => Part(PersonParts.Others); set => SetPart(PersonParts.Others, value); }

    public int SkinChoice
    {
        get => SelectedComponent is SkinComponent s ? s.Parts switch { SkinParts.Face => 0, SkinParts.Body => 1, _ => 2 } : 2;
        set
        {
            if (value < 0 || value == SkinChoice) return;
            var parts = value switch { 0 => SkinParts.Face, 1 => SkinParts.Body, _ => SkinParts.Both };
            ChangeComponent<SkinComponent>(s => s with { Parts = parts }, MaskCommit.Now);
        }
    }

    public double Feather
    {
        get => SelectedComponent is RadialComponent r ? r.Feather : 50;
        set { if (Math.Abs(value - Feather) > 0.01) ChangeComponent<RadialComponent>(r => r with { Feather = (float)value }, MaskCommit.Soon); }
    }

    public double BrushSize
    {
        get => _brushSize;
        set { if (SetProperty(ref _brushSize, Math.Clamp(value, 1, 100))) Owner.RedrawView(); }
    }

    public double BrushFeather
    {
        get => _brushFeather;
        set { if (SetProperty(ref _brushFeather, Math.Clamp(value, 0, 100))) Owner.RedrawView(); }
    }

    public double BrushFlow { get => _brushFlow; set => SetProperty(ref _brushFlow, Math.Clamp(value, 1, 100)); }
    public int BrushMode { get => _brushMode; set { if (value >= 0) SetProperty(ref _brushMode, value); } }

    // The diameter as a share of the long side; finer steps at the small end.
    public float BrushShare => (float)(0.004 + Math.Pow(BrushSize / 100, 2) * 0.4);

    public string Status
    {
        get
        {
            if (Selected is not { } mask) return "";
            var states = mask.Components.Select(c => (Component: c, State: Owner.StatusOf(c))).ToList();
            if (states.Any(s => s.State == AiStatus.Unavailable)) return Loc.T("The AI model isn't available, so this mask has no effect.");
            if (states.Any(s => s.State == AiStatus.Pending)) return Loc.T("Analyzing…");
            if (states.FirstOrDefault(s => s.State == AiStatus.NotFound).Component is { } lost)
                return lost is PersonComponent or SkinComponent ? Loc.T("Person not found") : Loc.T("Object not found");
            if (mask.Components.Any(c => c is BrushComponent { Strokes.Count: >= BrushComponent.MaxStrokes }))
                return Loc.T("This brush is full. Add another brush to go on.");
            return "";
        }
    }

    public bool HasStatus => Status.Length > 0;

    public BrushDraft? Draft => _stroke == null ? null
        : new BrushDraft(_stroke, BrushShare, (float)BrushFeather, (float)BrushFlow, _strokeErases);

    public void BeginStroke(double u, double v, bool erase)
    {
        if (SelectedComponent is not BrushComponent brush || brush.Strokes.Count >= BrushComponent.MaxStrokes) return;
        if (Owner.PhoneStage) Compact = true;
        _strokeErases = erase || BrushMode == 1;
        _stroke = [((float)u, (float)v)];
        Owner.RedrawView();
    }

    public void ContinueStroke(double u, double v)
    {
        if (_stroke == null) return;
        _stroke.Add(((float)u, (float)v));
        Owner.RedrawView();
    }

    public void EndStroke()
    {
        if (_stroke is not { } points) return;
        _stroke = null;
        var points16 = StrokePoints.Simplified(points, Owner.SourceAspect, BrushShare * 0.05f);
        var stroke = new BrushStroke(points16, BrushShare, (float)BrushFeather, (float)BrushFlow, _strokeErases);
        ChangeComponent<BrushComponent>(b => b with { Strokes = [.. b.Strokes, stroke] }, MaskCommit.Now);
        Owner.RedrawView();
    }

    public void BeginDrag(MaskHandle handle, double u, double v)
    {
        if (SelectedComponent is not { } component) return;
        if (Owner.PhoneStage) Compact = true;
        Owner.CommitMasks();
        _drag = (handle, component, (u, v));
    }

    public void DragTo(double u, double v)
    {
        if (_drag is not { } drag) return;
        var (w, h) = Owner.SourceSize;
        var moved = MaskHandles.Drag(drag.Start, drag.Handle, w, h, drag.From, (u, v));
        ChangeComponent<MaskComponent>(_ => moved, MaskCommit.Live);
    }

    public void EndDrag()
    {
        if (_drag == null) return;
        _drag = null;
        Owner.MasksChanged(MaskCommit.Now);
    }

    public void CancelTool()
    {
        _stroke = null;
        if (_drag is { } drag)
        {
            _drag = null;
            ChangeComponent<MaskComponent>(_ => drag.Start, MaskCommit.Live);
        }
        Owner.RedrawView();
    }
}
