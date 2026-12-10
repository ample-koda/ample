// The UI tests drive real Studio windows with the real mouse and keyboard focus: two windows at once take each other's key presses and focus,
// so the test classes run one after another, never in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
