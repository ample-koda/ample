namespace Ample.Serendipity.Tests;

/// <summary>Source control for a test: the choices are in a folder of the test, never in the settings of the person who runs it.</summary>
internal static class SourceControlTestHome
{
    /// <summary>Turns source control on without making a revision: the first act or read makes the first one.</summary>
    /// <param name="session">The session.</param>
    /// <param name="home">The folder for the choices.</param>
    /// <returns>The session.</returns>
    public static StudioSession WithSourceControl(this StudioSession session, string home)
    {
        session.SourceControlChoices = new SourceControlChoices(home);
        session.SourceControlChoices.Write(session.ProjectRoot, AmpleSourceControl.ProviderId, true);
        session.RefreshSourceControl();
        Assert.True(session.SourceControl.IsOn);
        return session;
    }
}
