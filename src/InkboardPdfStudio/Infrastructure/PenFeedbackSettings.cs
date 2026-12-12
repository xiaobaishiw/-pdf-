using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 关闭 Windows 为笔输入绘制的系统反馈（落笔/点按的涟漪与笔尖动画）。
/// 应用本身已经绘制了笔尖高亮；系统反馈会在每次落笔的第一点额外留下
/// 一个短暂的笔尖状图形，看起来像残留的笔尖。
/// </summary>
internal static class PenFeedbackSettings
{
    private const uint FeedbackPenBarrelVisualization = 2;
    private const uint FeedbackPenTap = 3;
    private const uint FeedbackPenDoubleTap = 4;
    private const uint FeedbackPenPressAndHold = 5;
    private const uint FeedbackPenRightTap = 6;
    private const uint FeedbackGesturePressAndTap = 11;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowFeedbackSetting(
        IntPtr hwnd,
        uint feedback,
        uint flags,
        uint size,
        ref int configuration);

    public static void DisablePenVisualFeedback(Window window)
    {
        if (window is null)
        {
            return;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // 0 == FALSE：关闭对应反馈；size 必须等于 sizeof(BOOL)。
        var disabled = 0;
        var applied = 0;
        foreach (var feedback in new[]
                 {
                     FeedbackPenBarrelVisualization,
                     FeedbackPenTap,
                     FeedbackPenDoubleTap,
                     FeedbackPenPressAndHold,
                     FeedbackPenRightTap,
                     FeedbackGesturePressAndTap,
                 })
        {
            try
            {
                if (SetWindowFeedbackSetting(handle, feedback, 0, (uint)sizeof(int), ref disabled))
                {
                    applied++;
                }
            }
            catch (EntryPointNotFoundException)
            {
                // 旧版 Windows 不提供该 API；保持系统默认行为即可。
                return;
            }
            catch (DllNotFoundException)
            {
                return;
            }
        }

        DebugLog.Write($"[Input] Windows pen visual feedback disabled ({applied}/6).");
    }
}
