using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What the New profile dialog returns: the new profile's name and how it signs in.</summary>
internal sealed record NewProfileResult(string Name, string Provider);

/// <summary>One sign-in choice: the provider, its name as the app shows it elsewhere, and a line of help.</summary>
internal sealed record ProviderChoice(string Provider, string Name, string Description);

/// <summary>
/// The New profile dialog without the window: the name (today's validation and messages), the sign-in choice, and
/// whether Create is allowed. Profiles have no colour today, so there is none to choose.
/// </summary>
internal sealed class NewProfileModel
{
    private readonly Func<string, string?> _rule;

    /// <summary>The providers Core supports, in the order the Profiles window lists them.</summary>
    public static IReadOnlyList<ProviderChoice> Choices { get; } =
    [
        new(Providers.Login, TrayText.ProviderName(Providers.Login), "A Claude.ai account (Pro, Max, Team)"),
        new(Providers.Vertex, TrayText.ProviderName(Providers.Vertex), "Billed to a Google Cloud project"),
        new(Providers.ApiKey, TrayText.ProviderName(Providers.ApiKey), "An Anthropic Console key"),
        new(Providers.Token, TrayText.ProviderName(Providers.Token), "A long-lived token from claude setup-token"),
    ];

    public NewProfileModel(IEnumerable<string> existingNames) => _rule = InputDialog.ProfileNameRule(existingNames);

    private string _name = "";

    /// <summary>What is typed. Lowercased as it is typed, as today; validated trimmed.</summary>
    public string Name
    {
        get => _name;
        set => _name = (value ?? "").ToLowerInvariant();
    }

    public string Provider { get; set; } = Providers.Login;

    /// <summary>The line under the box while there is no error: today's help text.</summary>
    public string Hint => InputDialog.ProfileNameHint;

    /// <summary>
    /// null: the name is acceptable. "": nothing typed yet (not acceptable, nothing to say). Otherwise today's message.
    /// </summary>
    public string? Error
    {
        get
        {
            var text = _name.Trim();
            return text.Length == 0 ? "" : _rule(text);
        }
    }

    public bool CanCreate => Error == null;

    /// <summary>The name and provider to create, or null while <see cref="CanCreate"/> is false.</summary>
    public NewProfileResult? Result => CanCreate ? new NewProfileResult(_name.Trim(), Provider) : null;
}
