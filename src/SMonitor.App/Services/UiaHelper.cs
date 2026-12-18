using System.Windows.Automation;

namespace SMonitor.App.Services;

/// <summary>Safety net for the typing corrector: never touch text typed into password fields.</summary>
public static class UiaHelper
{
    /// <summary>
    /// True when the focused UI element is a password box. UI Automation can be slow or hang in some apps,
    /// so the query is time-boxed; on timeout we answer "yes, it might be secret" (= do not touch).
    /// </summary>
    public static bool IsPasswordFocused(int timeoutMs = 150)
    {
        try
        {
            var task = Task.Run(() =>
            {
                var el = AutomationElement.FocusedElement;
                return el != null && el.Current.IsPassword;
            });
            return task.Wait(timeoutMs) ? task.Result : true;
        }
        catch { return false; }
    }
}
