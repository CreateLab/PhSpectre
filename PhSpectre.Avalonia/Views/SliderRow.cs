using System;
using global::Avalonia;
using global::Avalonia.Automation;
using global::Avalonia.Controls;
using global::Avalonia.Data;
using global::Avalonia.Layout;
using global::Avalonia.Media;

namespace PhSpectre.Avalonia.Views;

// A labelled slider of the inspector with its value. Set Minimum and Maximum before Value.
public sealed class SliderRow : Grid
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<SliderRow, string?>(nameof(Label));
    // The accessible name, where it says more than the label.
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<SliderRow, string?>(nameof(Hint));
    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<SliderRow, double>(nameof(Minimum), -100);
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<SliderRow, double>(nameof(Maximum), 100);
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<SliderRow, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);
    // Where a double tap returns the thumb.
    public static readonly StyledProperty<double> DefaultProperty = AvaloniaProperty.Register<SliderRow, double>(nameof(Default));
    // A .NET number format for the value on the right.
    public static readonly StyledProperty<string> FormatProperty = AvaloniaProperty.Register<SliderRow, string>(nameof(Format), "+0;-0;0");
    // Colours from the minimum to the maximum, as "#RRGGBB,#RRGGBB,…", for sliders that control colour.
    public static readonly StyledProperty<string?> TrackColorsProperty = AvaloniaProperty.Register<SliderRow, string?>(nameof(TrackColors));
    public static readonly StyledProperty<double> LabelWidthProperty = AvaloniaProperty.Register<SliderRow, double>(nameof(LabelWidth), 96);

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Hint { get => GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Default { get => GetValue(DefaultProperty); set => SetValue(DefaultProperty, value); }
    public string Format { get => GetValue(FormatProperty); set => SetValue(FormatProperty, value); }
    public string? TrackColors { get => GetValue(TrackColorsProperty); set => SetValue(TrackColorsProperty, value); }
    public double LabelWidth { get => GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }

    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _slider = new() { Minimum = -100, Maximum = 100 };
    private readonly TextBlock _text = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    public SliderRow()
    {
        ColumnDefinitions = [new ColumnDefinition(96, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(56, GridUnitType.Pixel)];
        _label.Classes.Add("hint");
        _slider.Classes.Add("v2");
        _text.Classes.Add("mono-data");
        SetColumn(_slider, 1);
        SetColumn(_text, 2);
        Children.Add(_label);
        Children.Add(_slider);
        Children.Add(_text);
        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty) SetCurrentValue(ValueProperty, _slider.Value);
        };
        ShowValue();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_slider == null) return; // the base class sets properties while being built
        var p = change.Property;
        if (p == MinimumProperty) _slider.Minimum = Minimum;
        else if (p == MaximumProperty) _slider.Maximum = Maximum;
        else if (p == ValueProperty) { _slider.Value = Value; ShowValue(); }
        else if (p == DefaultProperty) SliderTapToSeek.SetDefault(_slider, Default);
        else if (p == FormatProperty) ShowValue();
        else if (p == LabelWidthProperty) ColumnDefinitions[0].Width = new GridLength(LabelWidth);
        else if (p == LabelProperty) { _label.Text = Label; UpdateName(); }
        else if (p == HintProperty) UpdateName();
        else if (p == TrackColorsProperty) ShowTrack();
    }

    private void UpdateName() => AutomationProperties.SetName(_slider, Hint ?? Label ?? "");

    private void ShowTrack()
    {
        var colours = TrackColors?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (colours is not { Length: > 1 })
        {
            _slider.Classes.Remove("tinted");
            _slider.ClearValue(Slider.BackgroundProperty);
            return;
        }
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        };
        for (int i = 0; i < colours.Length; i++)
            brush.GradientStops.Add(new GradientStop(Color.Parse(colours[i]), (double)i / (colours.Length - 1)));
        _slider.Background = brush;
        if (!_slider.Classes.Contains("tinted")) _slider.Classes.Add("tinted");
    }

    private void ShowValue() => _text.Text = Value.ToString(Format);
}
