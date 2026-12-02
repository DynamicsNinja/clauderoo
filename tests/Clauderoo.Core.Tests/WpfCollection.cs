namespace Clauderoo.Core.Tests;

/// <summary>
/// Tests that create WPF objects run one class at a time, as <see cref="WinFormsCollection"/> does: they share one
/// WPF Application, its theme and its thread (see <see cref="Sta.RunWpf"/>).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfCollection
{
    public const string Name = "Wpf";
}
