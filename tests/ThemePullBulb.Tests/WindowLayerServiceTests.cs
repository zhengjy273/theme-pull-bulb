using System.Runtime.InteropServices;
using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public class WindowLayerServiceTests
{
    private const int QUNS_NOT_PRESENT = 1;
    private const int QUNS_BUSY = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;
    private const int QUNS_ACCEPTS_NOTIFICATIONS = 5;
    private const int QUNS_QUIET_TIME = 6;
    private const int QUNS_APP = 7;

    [Theory]
    [InlineData(QUNS_NOT_PRESENT)]
    [InlineData(QUNS_BUSY)]
    [InlineData(QUNS_ACCEPTS_NOTIFICATIONS)]
    [InlineData(QUNS_QUIET_TIME)]
    [InlineData(QUNS_APP)]
    public void EvaluateFullscreenState_AutoHideTaskbarWithCaptionedWindow_DoesNotFalsePositive(int notificationState)
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: true,
            isSameMonitor: true,
            hasVisibleTaskbar: false,
            hasCaption: true,
            hasNotificationState: true,
            notificationState: notificationState);

        Assert.False(result);
    }

    [Theory]
    [InlineData(QUNS_RUNNING_D3D_FULL_SCREEN)]
    [InlineData(QUNS_PRESENTATION_MODE)]
    public void EvaluateFullscreenState_ExplicitD3DFullscreenOrPresentationOnSameMonitor_ReturnsTrue(int notificationState)
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: true,
            isSameMonitor: true,
            hasVisibleTaskbar: false,
            hasCaption: true,
            hasNotificationState: true,
            notificationState: notificationState);

        Assert.True(result);
    }

    [Fact]
    public void EvaluateFullscreenState_AutoHideTaskbarWithBorderlessWindowCoveringMonitor_ReturnsTrue()
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: true,
            isSameMonitor: true,
            hasVisibleTaskbar: false,
            hasCaption: false,
            hasNotificationState: true,
            notificationState: QUNS_ACCEPTS_NOTIFICATIONS);

        Assert.True(result);
    }

    [Fact]
    public void EvaluateFullscreenState_VisibleTaskbarAndWindowCoversFullMonitor_ReturnsTrue()
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: true,
            isSameMonitor: true,
            hasVisibleTaskbar: true,
            hasCaption: true,
            hasNotificationState: true,
            notificationState: QUNS_ACCEPTS_NOTIFICATIONS);

        Assert.True(result);
    }

    [Fact]
    public void EvaluateFullscreenState_VisibleTaskbarAndNormalMaximizedWindow_ReturnsFalse()
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: false,
            isSameMonitor: true,
            hasVisibleTaskbar: true,
            hasCaption: true,
            hasNotificationState: true,
            notificationState: QUNS_ACCEPTS_NOTIFICATIONS);

        Assert.False(result);
    }

    [Fact]
    public void EvaluateFullscreenState_FullscreenOnDifferentMonitor_ReturnsFalse()
    {
        bool result = WindowLayerService.EvaluateFullscreenState(
            coversSelfMonitor: false,
            isSameMonitor: false,
            hasVisibleTaskbar: true,
            hasCaption: false,
            hasNotificationState: true,
            notificationState: QUNS_RUNNING_D3D_FULL_SCREEN);

        Assert.False(result);
    }

    [Fact]
    public void HandleWindowMessage_MouseActivate_ReturnsNoActivateAndMarksHandled()
    {
        var service = new WindowLayerService();
        bool handled = false;

        IntPtr result = service.HandleWindowMessage(
            IntPtr.Zero,
            msg: 0x0021, // WM_MOUSEACTIVATE
            IntPtr.Zero,
            IntPtr.Zero,
            alwaysOnTop: true,
            onImmersiveColorSetChanged: null,
            ref handled);

        Assert.True(handled);
        Assert.Equal(new IntPtr(3), result);
    }

    [Fact]
    public void HandleWindowMessage_SysCommandMinimize_BlockedOnlyWhenNotAlwaysOnTop()
    {
        var service = new WindowLayerService();

        bool handledBottom = false;
        service.HandleWindowMessage(
            IntPtr.Zero,
            msg: 0x0112, // WM_SYSCOMMAND
            wParam: new IntPtr(0xF020), // SC_MINIMIZE
            IntPtr.Zero,
            alwaysOnTop: false,
            onImmersiveColorSetChanged: null,
            ref handledBottom);
        Assert.True(handledBottom);

        bool handledTop = false;
        service.HandleWindowMessage(
            IntPtr.Zero,
            msg: 0x0112,
            wParam: new IntPtr(0xF020),
            IntPtr.Zero,
            alwaysOnTop: true,
            onImmersiveColorSetChanged: null,
            ref handledTop);
        Assert.False(handledTop);
    }

    [Fact]
    public void HandleWindowMessage_SettingChangeImmersiveColorSet_InvokesCallback()
    {
        var service = new WindowLayerService();
        int invoked = 0;
        bool handled = false;
        IntPtr strPtr = Marshal.StringToHGlobalUni("ImmersiveColorSet");

        try
        {
            service.HandleWindowMessage(
                IntPtr.Zero,
                msg: 0x001A, // WM_SETTINGCHANGE
                IntPtr.Zero,
                strPtr,
                alwaysOnTop: true,
                onImmersiveColorSetChanged: () => invoked++,
                ref handled);
        }
        finally
        {
            Marshal.FreeHGlobal(strPtr);
        }

        Assert.Equal(1, invoked);
        Assert.False(handled);
    }
}
