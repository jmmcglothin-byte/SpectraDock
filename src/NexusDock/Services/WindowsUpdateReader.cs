using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NexusDock.Services;

// Use the machine's configured Windows Update source. Never create a downloader,
// installer or reboot task. All WUA objects stay on the same background thread.
internal static class WindowsUpdateReader
{
    private static object Create(string name) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(name, throwOnError: true));

    private static void Release(object value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    internal static WindowsUpdateStatus Read(bool online) => Read(online, Create);

    internal static WindowsUpdateStatus Read(bool online, Func<string, object> create)
    {
        object info = null, session = null, searcher = null, result = null, updates = null;
        bool restart = false, incomplete = false;
        var items = new List<WindowsPatch>();
        try
        {
            try
            {
                info = create("Microsoft.Update.SystemInfo");
                restart = (bool)((dynamic)info).RebootRequired;
            }
            catch (Exception ex) { incomplete = true; Log.Error("Windows restart status", ex); }
            session = create("Microsoft.Update.Session");
            ((dynamic)session).ClientApplicationID = "SpectraDock";
            searcher = ((dynamic)session).CreateUpdateSearcher();
            ((dynamic)searcher).Online = online;
            result = ((dynamic)searcher).Search("IsInstalled=0 and IsHidden=0");
            incomplete |= (int)((dynamic)result).ResultCode != 2; // orcSucceeded
            updates = ((dynamic)result).Updates;
            int count = ((dynamic)updates).Count;
            for (int i = 0; i < count; i++)
            {
                object update = null, identity = null;
                try
                {
                    update = ((dynamic)updates)[i];
                    identity = ((dynamic)update).Identity;
                    string id = ((dynamic)identity).UpdateID;
                    string title = ((dynamic)update).Title;
                    string description = ((dynamic)update).Description;
                    bool downloaded = ((dynamic)update).IsDownloaded;
                    bool driver = (int)((dynamic)update).Type == 2;
                    if (driver)
                    {
                        // Driver-specific metadata isn't exposed by every WUA dispatch object.
                        try
                        {
                            string maker = ((dynamic)update).DriverManufacturer;
                            string model = ((dynamic)update).DriverModel;
                            DateTime date = ((dynamic)update).DriverVerDate;
                            description = $"{maker} · {model} · {date:d}\n" + description;
                        }
                        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
                    }
                    items.Add(new WindowsPatch(id, title, description ?? "", downloaded, driver));
                }
                catch (Exception ex) { incomplete = true; Log.Error("Windows update details", ex); }
                finally { Release(identity); Release(update); }
            }
        }
        catch (Exception ex) { incomplete = true; Log.Error("Windows update check", ex); }
        finally
        {
            Release(updates); Release(result); Release(searcher); Release(session); Release(info);
        }
        return new WindowsUpdateStatus(items.ToArray(), restart, online, DateTimeOffset.Now, incomplete);
    }
}
