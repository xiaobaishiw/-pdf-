using System.Windows.Input;

namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// Device adapter. It converts WPF/promoted input into the application-level button event.
/// Action lookup and execution intentionally live elsewhere.
/// </summary>
public static class PenButtonInputService
{
    public static PenButtonAction GetAction(MouseButton button, bool isPenInput)
        => isPenInput && button is (MouseButton.Right or MouseButton.Middle)
            ? PenButtonAction.SelectionGesture
            : PenButtonAction.None;

    public static bool TryGetAction(
        MouseButtonEventArgs e,
        StylusDevice? activeStylusDevice,
        out PenButtonAction action)
    {
        var stylusDevice = e.StylusDevice ?? activeStylusDevice ?? Stylus.CurrentStylusDevice;
        var isPenInput = e.StylusDevice is not null ||
                         (activeStylusDevice is not null &&
                          stylusDevice is not null &&
                          stylusDevice.InRange &&
                          ReferenceEquals(stylusDevice, activeStylusDevice)) ||
                         // 厂商驱动把笔按键映射成“右键单击/鼠标中键”时，注入的鼠标事件
                         // 不带笔身份。只要笔仍在感应范围内就按笔按键归类——否则这些按键
                         // 永远不会出现在“数位笔按键设置”里，无法绑定任何动作。
                         Stylus.CurrentStylusDevice is { InRange: true };
        action = GetAction(e.ChangedButton, isPenInput);
        return action != PenButtonAction.None;
    }

    public static PenButtonInputEvent CreateStylusButtonEvent(
        string buttonId,
        string? rawName,
        PenButtonPhase phase,
        string? deviceId = null)
        => new(
            PenButtonBindingIdentity.NormalizeDeviceId(deviceId),
            PenButtonBindingIdentity.NormalizeButtonId(buttonId),
            phase,
            DateTimeOffset.UtcNow,
            GetModifiersSafely(),
            rawName,
            IsPromotedMouseEvent: false);

    public static string GetDeviceId(StylusDevice? stylusDevice)
    {
        if (stylusDevice?.TabletDevice is { } tablet)
        {
            var product = string.IsNullOrWhiteSpace(tablet.ProductId) ? tablet.Name : tablet.ProductId;
            if (!string.IsNullOrWhiteSpace(product))
            {
                return $"tablet:{tablet.Id}:{product.Trim()}";
            }

            return $"tablet:{tablet.Id}";
        }

        return PenButtonBindingIdentity.AnyDevice;
    }

    public static PenButtonInputEvent CreatePromotedMouseEvent(
        string buttonId,
        PenButtonPhase phase,
        string? deviceId = null,
        string? rawName = null)
        => new(
            PenButtonBindingIdentity.NormalizeDeviceId(deviceId),
            PenButtonBindingIdentity.NormalizeButtonId(buttonId),
            phase,
            DateTimeOffset.UtcNow,
            GetModifiersSafely(),
            RawName: rawName,
            IsPromotedMouseEvent: true);

    /// <summary>
    /// 提升鼠标事件本身没有物理按钮名，但事件里的 StylusDevice 仍带着各按钮的按下状态。
    /// 取出当前按下的侧键名，让提升通道也能命中该物理按键的统一绑定。
    /// </summary>
    public static string? GetHeldSideButtonName(StylusDevice? stylusDevice)
    {
        if (stylusDevice is null)
        {
            return null;
        }

        try
        {
            foreach (var button in stylusDevice.StylusButtons)
            {
                if (button.StylusButtonState == StylusButtonState.Down &&
                    PenButtonMapping.IsSideButton(button.Name))
                {
                    return button.Name;
                }
            }
        }
        catch (Exception)
        {
            // 个别驱动读取按钮状态会抛异常；识别物理侧键只是增强路径，失败即放弃。
            return null;
        }

        return null;
    }

    private static ModifierKeys GetModifiersSafely()
    {
        try
        {
            return Keyboard.Modifiers;
        }
        catch (InvalidOperationException)
        {
            return ModifierKeys.None;
        }
    }
}
