using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Services;
using PhSpectre.Localization;

namespace PhSpectre.Avalonia.ViewModels;

public partial class SettingsViewModel
{
    private readonly SemaphoreSlim _mcpGate = new(1, 1);

    [ObservableProperty] private bool _mcpEnabled;
    [ObservableProperty] private McpStatus _mcpStatus = McpStatus.Off;
    [ObservableProperty] private string _mcpError = "";

    public AppAutomation? McpAutomation { get; set; }

    // Long enough to cover the agent thinking between two calls.
    private static readonly TimeSpan McpQuiet = TimeSpan.FromSeconds(45);
    private DispatcherTimer? _mcpQuietTimer;
    private int _mcpCalls;
    private bool _mcpDismissed;

    [ObservableProperty] private bool _mcpWorking;
    [ObservableProperty] private int _mcpSaving;

    public bool HasMcpSaving => McpSaving > 0;
    public string McpSavingText => Loc.F("Photos still being saved: {0}", McpSaving);

    partial void OnMcpSavingChanged(int value)
    {
        OnPropertyChanged(nameof(HasMcpSaving)); OnPropertyChanged(nameof(McpSavingText));
    }

    public void McpCallStarted()
    {
        _mcpCalls++;
        _mcpQuietTimer?.Stop();
        McpWorking = !_mcpDismissed;
    }

    public void McpCallEnded()
    {
        if (--_mcpCalls > 0) return;
        if (_mcpQuietTimer == null)
        {
            _mcpQuietTimer = new DispatcherTimer { Interval = McpQuiet };
            _mcpQuietTimer.Tick += (_, _) =>
            {
                if (_mcpCalls > 0 || McpSaving > 0) return;
                _mcpQuietTimer.Stop();
                McpWorking = false;
                _mcpDismissed = false;
            };
        }
        _mcpQuietTimer.Start();
    }

    [RelayCommand]
    private void DismissMcpOverlay()
    {
        _mcpDismissed = true;
        McpWorking = false;
    }

    public bool McpAvailable => McpBridge.IsAvailable;
    public string McpUrl => McpBridge.Url;
    public string McpConfigText => $"claude mcp add --transport http phspectre {McpBridge.Url}";
    public bool McpRunning => McpStatus == McpStatus.Running;
    public bool McpFailed => McpStatus == McpStatus.Error;
    public bool McpBusy => McpStatus == McpStatus.Starting;
    public bool McpIdle => McpStatus == McpStatus.Off;
    public bool HasMcpError => McpError.Length > 0;

    public string McpStatusText => McpStatus switch
    {
        McpStatus.Running => Loc.T("MCP server is on"),
        McpStatus.Starting => Loc.T("MCP server is starting…"),
        McpStatus.Error => Loc.T("MCP server failed to start"),
        _ => Loc.T("MCP server is off"),
    };

    partial void OnMcpEnabledChanged(bool value) => _ = ApplyMcpAsync(value);

    partial void OnMcpStatusChanged(McpStatus value)
    {
        OnPropertyChanged(nameof(McpRunning)); OnPropertyChanged(nameof(McpFailed));
        OnPropertyChanged(nameof(McpBusy)); OnPropertyChanged(nameof(McpIdle));
        OnPropertyChanged(nameof(McpStatusText));
    }

    partial void OnMcpErrorChanged(string value) => OnPropertyChanged(nameof(HasMcpError));

    [RelayCommand]
    private void ToggleMcp() => McpEnabled = !McpEnabled;

    private async Task ApplyMcpAsync(bool enable)
    {
        if (!McpBridge.IsAvailable || McpAutomation is not { } automation) return;
        await _mcpGate.WaitAsync();
        try
        {
            if (enable != McpEnabled) return;
            McpError = "";
            if (!enable)
            {
                await McpBridge.Stop!();
                McpWorking = false;
                McpStatus = McpStatus.Off;
                return;
            }
            McpStatus = McpStatus.Starting;
            var error = await McpBridge.Start!(automation, McpBridge.Port);
            McpError = error ?? "";
            McpStatus = error == null ? McpStatus.Running : McpStatus.Error;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("MCP server", ex);
            McpError = ex.Message;
            McpStatus = McpStatus.Error;
        }
        finally { _mcpGate.Release(); }
    }
}
