// Keeps a window out of the menu mode when the user releases the Alt key. Windows starts that mode after an Alt press,
// and the menu bar then takes the next keys. This also occurs after a shortcut with Alt, if Alt goes up first.
// It also hides the underlines of the menu letters again. Windows Forms shows them at the Alt press and keeps them.
using System.Reflection;

namespace LrcEditor;

/// <summary>
/// A window passes its messages to IsMenuRequest and drops those that give true. F10 and Alt with a menu letter still
/// open the menu.
/// </summary>
public sealed class AltKeyRelease : IMessageFilter
{
    private const int WM_KEY_DOWN = 0x0100;
    private const int WM_KEY_UP = 0x0101;
    private const int WM_SYS_KEY_DOWN = 0x0104;
    private const int WM_SYS_KEY_UP = 0x0105;
    private const int WM_SYS_COMMAND = 0x0112;
    private const int SC_KEY_MENU = 0xF100;

    // Windows uses the low 4 bits of the command itself.
    private const int COMMAND_MASK = 0xFFF0;

    private static readonly AltKeyRelease FILTER = new();

    // True if the last key message was the release of Alt. F10 sends the same menu request, and only this tells them
    // apart.
    private static bool _altReleased;

    private static event Action? Released;

    private AltKeyRelease()
    {
    }

    /// <summary>Starts to watch the keys of the UI thread. Call it once, before the first window opens.</summary>
    public static void Watch() => Application.AddMessageFilter(FILTER);

    /// <summary>
    /// Hides the underlines of the menu letters when Alt goes up and when another window becomes active. They stay
    /// while the menu is open, because its letters work then. Windows Forms hides them when the menu closes.
    /// </summary>
    public static void HideUnderlinesAfterUse(Form form, MenuStrip menu)
    {
        var menuActive = false;
        menu.MenuActivate += (_, _) => menuActive = true;
        menu.MenuDeactivate += (_, _) => menuActive = false;
        // Another window gets the release of Alt after Alt+Tab.
        form.Deactivate += (_, _) => Hide();
        Released += Hide;
        form.Disposed += (_, _) => Released -= Hide;

        void Hide()
        {
            if (!menuActive) TryHideUnderlines();
        }
    }

    /// <summary>
    /// Hides the underlines of all menus. Windows Forms has no public member for this, only an internal property.
    /// Returns false if this version of Windows Forms does not have it. The underlines then stay.
    /// </summary>
    public static bool TryHideUnderlines()
    {
        const BindingFlags ANY = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public
                                 | BindingFlags.NonPublic;
        var type = typeof(ToolStripManager).GetNestedType("ModalMenuFilter", ANY);
        var filter = type?.GetProperty("Instance", ANY)?.GetValue(null);
        if (filter is null || type?.GetProperty("ShowUnderlines", ANY) is not { CanWrite: true } underlines)
            return false;
        underlines.SetValue(filter, false);
        return true;
    }

    /// <summary>True if the message asks for the menu mode because of an Alt release.</summary>
    public static bool IsMenuRequest(in Message m) =>
        _altReleased && m.Msg == WM_SYS_COMMAND && ((int)m.WParam.ToInt64() & COMMAND_MASK) == SC_KEY_MENU
        && m.LParam == IntPtr.Zero;

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg is WM_KEY_DOWN or WM_KEY_UP or WM_SYS_KEY_DOWN or WM_SYS_KEY_UP)
        {
            _altReleased = m.Msg is WM_KEY_UP or WM_SYS_KEY_UP && (Keys)m.WParam.ToInt64() == Keys.Menu;
            if (_altReleased) Released?.Invoke();
        }
        return false;
    }
}
