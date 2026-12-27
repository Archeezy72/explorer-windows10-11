using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace ExplorerPanel;

/// <summary>
/// Запуск вместе с Windows через задачу «при входе». Программы из раздела Run проводник запускает строго
/// по очереди, и из-за медленных соседей панель появлялась бы через минуты после включения.
/// </summary>
internal static class AutoStart
{
    /// <summary>С этим ключом панель сначала дожидается готовности рабочего стола.</summary>
    public const string Argument = "--startup";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string RunName = "ExplorerPanel";
    // Задачи общие для всего компьютера, поэтому у каждого пользователя своё имя.
    private static readonly string TaskName = $"ExplorerPanel ({Environment.UserName})";

    public static bool Enabled
    {
        get => TaskEnabled() || RunEnabled();
        set
        {
            if (!value) { DeleteTask(); DeleteRun(); }
            else if (CreateTask()) DeleteRun();
            else // планировщик запрещён или отключён: пусть медленно, но запустится
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                key.SetValue(RunName, $"\"{Environment.ProcessPath}\" {Argument}");
            }
        }
    }

    /// <summary>Переводит на задачу тех, у кого автозапуск включён прежней версией. Отключённый в диспетчере задач не трогает.</summary>
    public static void Upgrade()
    {
        if (RunEnabled()) Enabled = true;
    }

    private static bool RunEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(RunName) == null) return false;
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return approved?.GetValue(RunName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    private static void DeleteRun()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        key?.DeleteValue(RunName, false);
    }

    private static dynamic Folder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    private static bool TaskEnabled()
    {
        try { return Folder().GetTask(TaskName).Enabled; }
        catch (Exception e) when (IsShellError(e)) { return false; }
    }

    private static void DeleteTask()
    {
        try { Folder().DeleteTask(TaskName, 0); }
        catch (Exception e) when (IsShellError(e)) { }
    }

    private static bool CreateTask()
    {
        var user = WindowsIdentity.GetCurrent().User!.Value;
        // Приоритет 4 — обычный: по умолчанию задачи работают в замедленном режиме.
        var xml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author">
                <UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel>
              </Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author"><Exec>
                <Command>{SecurityElement.Escape($"\"{Environment.ProcessPath}\"")}</Command><Arguments>{Argument}</Arguments>
              </Exec></Actions>
            </Task>
            """;
        try
        {
            Folder().RegisterTask(TaskName, xml, 6, null, null, 3); // создать или обновить; запуск от вошедшего пользователя
            return true;
        }
        catch (Exception e) when (IsShellError(e)) { return false; }
    }

    private static bool IsShellError(Exception e) => e is COMException or IOException or UnauthorizedAccessException
        or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}
