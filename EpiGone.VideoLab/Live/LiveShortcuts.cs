// Windows can return focus from a system overlay between key-down and key-up.
// Only run a local shortcut when the same window saw the whole unmodified press.
static class LiveShortcuts
{
    public static void Bind(Form window, Action<Keys> run)
    {
        Keys pressed = Keys.None;
        window.KeyDown += (_, e) => pressed = e.Modifiers == Keys.None ? e.KeyCode : Keys.None;
        window.Deactivate += (_, _) => pressed = Keys.None;
        window.KeyUp += (_, e) =>
        {
            Keys key = pressed;
            pressed = Keys.None;
            if (key != Keys.None && key == e.KeyCode && e.Modifiers == Keys.None)
                run(key);
        };
    }
}
