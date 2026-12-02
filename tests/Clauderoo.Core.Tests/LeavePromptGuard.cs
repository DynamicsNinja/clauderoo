using System.Runtime.CompilerServices;
using Clauderoo.Tray;
using Xunit.Sdk;

namespace Clauderoo.Core.Tests;

/// <summary>A test that forgets to answer the main window's "Save changes?" fails at once instead of hanging on a real dialog.</summary>
internal static class LeavePromptGuard
{
    [ModuleInitializer]
    internal static void Init() =>
        MainWindow.DefaultAskLeave = q => throw new XunitException("unexpected leave prompt: " + q);
}
