using System.Runtime.InteropServices;

namespace CodexMeter.Core.Services;

// Only the read-only probes may be repeated. UI actions must recheck the
// window at the point of invocation and must never be replayed on COM errors.
public interface IMuseSettingsView
{
    bool Safe();
    bool Expand();
    bool FindEntry();
    bool Enter();
    bool FindSettings();
    MusePersonal? ReadUsage();
    void Collapse();
    bool Close();
    bool IsClosed();
}

public sealed class MuseSettingsQuery(IMuseSettingsView view, Action<string> log,
    Func<long> milliseconds, Action<int> sleep)
{
    public MuseSettingsQuery(IMuseSettingsView view, Action<string> log)
        : this(view, log, () => Environment.TickCount64, Thread.Sleep) { }

    public MusePersonal? Run(bool minimized)
    {
        // Absolute deadlines from a single start, leaving time for cleanup
        // before the caller's 60 s watchdog. Keep interactive requests short.
        long start = milliseconds();
        long Elapsed() => milliseconds() - start;
        var stage = "准备菜单";
        bool expanded = false, entered = false, owned = false;

        bool Wait(string name, int deadline, Func<bool> probe)
        {
            stage = name;
            var began = Elapsed();
            int stale = 0;
            while (Elapsed() < deadline)
            {
                if (!view.Safe())
                {
                    log($"{name}中断（窗口状态变化），耗时={Elapsed() - began}ms");
                    return false;
                }
                try
                {
                    if (probe())
                    {
                        if (!view.Safe() || Elapsed() >= deadline)
                        {
                            log($"{name}中断（窗口状态变化或超时）");
                            return false;
                        }
                        log($"{name}就绪，耗时={Elapsed() - began}ms，控件失效={stale}");
                        return true;
                    }
                }
                catch (COMException ex) when (ex.HResult == unchecked((int)0x80040201)) // UIA_E_ELEMENTNOTAVAILABLE
                {
                    stale++;
                }
                sleep(Elapsed() - began < 2000 ? 180 : 500);
            }
            log($"{name}超时，耗时={Elapsed() - began}ms，控件失效={stale}");
            return false;
        }

        try
        {
            if (!view.Safe() || !view.Expand())
            {
                log("跳过：设置按钮不可用、已有菜单或窗口状态变化");
                return null;
            }
            expanded = true;
            if (!Wait("设置菜单项", minimized ? 20000 : 8000, view.FindEntry)) return null;
            stage = "进入设置";
            if (!view.Enter()) { log("设置入口已变化"); return null; }
            entered = true;
            if (!Wait("设置页", minimized ? 42000 : 16000, view.FindSettings)) return null;
            owned = true;
            var opened = Elapsed();
            MusePersonal? usage = null;
            // Let the section populate. Extra tokens may arrive after the
            // weekly progress bar, or may be absent on this plan.
            return Wait("用量", minimized ? 49000 : 24000, () =>
            {
                if (Elapsed() - opened < 850) return false;
                usage = view.ReadUsage();
                return usage != null && (usage.Extra != null || Elapsed() - opened >= 2500);
            }) ? usage : null;
        }
        catch (COMException ex)
        {
            log($"{stage}失败，HRESULT=0x{ex.HResult:X8}");
            return null;
        }
        finally
        {
            try
            {
                if (owned && view.Safe())
                {
                    if (view.Close())
                        Wait("关闭设置", (int)Math.Min(55000, Elapsed() + (minimized ? 8000 : 4000)), view.IsClosed);
                    else log("设置页已变化，未执行关闭");
                }
                else if (expanded && !entered && view.Safe()) view.Collapse();
            }
            catch (COMException ex) { log($"清理失败，HRESULT=0x{ex.HResult:X8}"); }
            log($"结束，耗时={Elapsed()}ms");
        }
    }
}
