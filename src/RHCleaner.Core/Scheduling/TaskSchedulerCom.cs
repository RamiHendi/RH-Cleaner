using System.Runtime.InteropServices;

namespace RHCleaner.Core.Scheduling;

/// <summary>
/// Manages the weekly automatic cleanup task via Windows Task Scheduler 2.0 COM (<c>Schedule.Service</c>).
/// Never spawns <c>schtasks.exe</c>.
/// </summary>
public sealed class TaskSchedulerCom
{
    public const string TaskName = "RH-Cleaner-WeeklyClean";

    private const int TaskCreateOrUpdate = 6;
    private const int TaskLogonInteractiveToken = 3;
    private const int TaskRunLevelHighest = 1;
    private const int TaskTriggerWeekly = 3;
    private const int TaskActionExec = 0;
    private const int SundayDayFlag = 1;
    private const string StartBoundary = "2026-01-04T03:00:00";
    private const int HResultFileNotFound = unchecked((int)0x80070002);
    private const int HResultPathNotFound = unchecked((int)0x80070003);

    /// <summary>
    /// Returns <see langword="true"/> if <see cref="TaskName"/> is registered in the root Task Scheduler folder.
    /// </summary>
    public bool IsRegistered()
    {
        object? serviceObj = null;
        object? rootFolderObj = null;
        object? taskObj = null;

        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType is null)
                return false;

            serviceObj = Activator.CreateInstance(schedulerType);
            if (serviceObj is null)
                return false;

            dynamic service = serviceObj;
            service.Connect();

            rootFolderObj = service.GetFolder("\\");
            if (rootFolderObj is null)
                return false;

            dynamic rootFolder = rootFolderObj;
            taskObj = rootFolder.GetTask(TaskName);
            return taskObj is not null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
        finally
        {
            ReleaseComObject(taskObj);
            ReleaseComObject(rootFolderObj);
            ReleaseComObject(serviceObj);
        }
    }

    /// <summary>
    /// Registers or removes the Sunday 03:00 elevated <c>--silent</c> weekly cleanup task.
    /// </summary>
    public bool SetWeeklySchedule(bool enable, string exePath)
    {
        if (enable && string.IsNullOrWhiteSpace(exePath))
            return false;

        object? serviceObj = null;
        object? rootFolderObj = null;
        object? taskDefObj = null;
        object? regInfoObj = null;
        object? principalObj = null;
        object? settingsObj = null;
        object? triggersObj = null;
        object? triggerObj = null;
        object? actionsObj = null;
        object? actionObj = null;
        object? registeredObj = null;

        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType is null)
                return false;

            serviceObj = Activator.CreateInstance(schedulerType);
            if (serviceObj is null)
                return false;

            dynamic service = serviceObj;
            service.Connect();

            rootFolderObj = service.GetFolder("\\");
            if (rootFolderObj is null)
                return false;

            dynamic rootFolder = rootFolderObj;

            if (!enable)
            {
                try
                {
                    rootFolder.DeleteTask(TaskName, 0);
                }
                catch (FileNotFoundException)
                {
                    return true;
                }
                catch (COMException ex) when (ex.HResult is HResultFileNotFound or HResultPathNotFound)
                {
                    return true;
                }

                return true;
            }

            taskDefObj = service.NewTask(0);
            if (taskDefObj is null)
                return false;

            dynamic taskDef = taskDefObj;

            regInfoObj = taskDef.RegistrationInfo;
            dynamic regInfo = regInfoObj;
            regInfo.Description = "RH-Cleaner weekly automatic cleanup";

            principalObj = taskDef.Principal;
            dynamic principal = principalObj;
            principal.RunLevel = TaskRunLevelHighest;

            settingsObj = taskDef.Settings;
            dynamic settings = settingsObj;
            settings.StartWhenAvailable = true;
            settings.DisallowStartIfOnBatteries = false;
            settings.StopIfGoingOnBatteries = false;
            settings.Enabled = true;

            triggersObj = taskDef.Triggers;
            dynamic triggers = triggersObj;
            triggerObj = triggers.Create(TaskTriggerWeekly);
            dynamic trigger = triggerObj;
            trigger.DaysOfWeek = SundayDayFlag;
            trigger.WeeksInterval = 1;
            trigger.StartBoundary = StartBoundary;

            actionsObj = taskDef.Actions;
            dynamic actions = actionsObj;
            actionObj = actions.Create(TaskActionExec);
            dynamic action = actionObj;
            action.Path = exePath;
            action.Arguments = "--silent";

            registeredObj = rootFolder.RegisterTaskDefinition(
                TaskName,
                taskDefObj,
                TaskCreateOrUpdate,
                null,
                null,
                TaskLogonInteractiveToken);

            return registeredObj is not null;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
        finally
        {
            ReleaseComObject(registeredObj);
            ReleaseComObject(actionObj);
            ReleaseComObject(actionsObj);
            ReleaseComObject(triggerObj);
            ReleaseComObject(triggersObj);
            ReleaseComObject(settingsObj);
            ReleaseComObject(principalObj);
            ReleaseComObject(regInfoObj);
            ReleaseComObject(taskDefObj);
            ReleaseComObject(rootFolderObj);
            ReleaseComObject(serviceObj);
        }
    }

    private static void ReleaseComObject(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
            Marshal.FinalReleaseComObject(obj);
    }
}
