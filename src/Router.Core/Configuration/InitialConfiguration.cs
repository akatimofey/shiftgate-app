using ChromeUrlRouter.Core.Profiles;

namespace ChromeUrlRouter.Core.Configuration;

/// <summary>
/// The configuration of a clean installation (v0.7 MSI, step M3, user decision 26.11.2026): Personal is the only
/// environment, there are no routing rules and unknown links ask. No corporate domains, client profiles or icons:
/// the user adds their own environments and rules in Settings.
/// </summary>
public static class InitialConfiguration
{
    /// <summary>Personal with the same name and colour as in every earlier version; always locked.</summary>
    public static RouterConfiguration Minimal { get; } = new(
        ProfileIds.Ask,
        [],
        [new BrowserProfile(ProfileIds.Personal, ProfileIds.Personal, "#375C41", Archived: false, Locked: true)]);
}
