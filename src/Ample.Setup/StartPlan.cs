namespace Ample.Setup
{
    /// <summary>
    /// What the last page of the Tune-up starts. With both studios installed the person chooses where "open the studio" opens it: in the browser (the web
    /// studio: AMPLE is started or restarted and the browser opens) or in Serendipity (the Windows studio, which needs no server). With only one studio there is
    /// nothing to choose. Plain code without Windows Forms, so that it can be tested.
    /// </summary>
    internal sealed class StartPlan
    {
        /// <summary>Gets a value indicating whether Serendipity is started.</summary>
        internal bool Serendipity { get; private set; }

        /// <summary>Gets a value indicating whether AMPLE (the web studio) is started or restarted and opened in the browser.</summary>
        internal bool Browser { get; private set; }

        /// <summary>Gets the arguments of the tray hub when it is started without opening the browser (null when the browser path is used).</summary>
        internal string HubArgumentsWithoutBrowser { get; private set; }

        /// <summary>Works out what to start.</summary>
        /// <param name="webPresent">Whether the web studio is installed.</param>
        /// <param name="nativePresent">Whether Serendipity is installed.</param>
        /// <param name="openInSerendipity">Whether the person chose Serendipity (only asked when both are installed).</param>
        /// <param name="openStudio">Whether "open the studio" is ticked.</param>
        /// <param name="mode">The mode of the Tune-up: fresh, update or reconfigure.</param>
        /// <returns>The plan.</returns>
        internal static StartPlan For(bool webPresent, bool nativePresent, bool openInSerendipity, bool openStudio, string mode)
        {
            StartPlan plan = new StartPlan();
            if (!openStudio) return plan;
            bool serendipity = nativePresent && (!webPresent || openInSerendipity);
            plan.Serendipity = serendipity;
            plan.Browser = !serendipity;
            // Serendipity chosen next to the web studio: an update or a changed setting still has to reach the running AMPLE (the hub restarts it), without a browser
            if (serendipity && webPresent && mode != "fresh") plan.HubArgumentsWithoutBrowser = "--restart-main";
            return plan;
        }
    }
}
