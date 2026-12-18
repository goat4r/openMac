using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;

namespace Dzmac.Core.Automation
{
    /// <summary>What Windows reports about the agent's scheduled tasks.</summary>
    internal sealed class AgentTaskStatus
    {
        public bool Installed { get; set; }

        public bool Enabled { get; set; }

        public bool Running { get; set; }

        public DateTime? LastRun { get; set; }

        public int? LastResult { get; set; }

        public string? Program { get; set; }
    }

    /// <summary>
    ///     Installs and removes the agent as two scheduled tasks that run as SYSTEM: "OpenMAC Agent" starts when the
    ///     computer boots and keeps running, and "OpenMAC Agent Logon" runs once at each sign-in for schedules that say
    ///     <c>logon</c>. Nothing is installed unless the user runs <c>omac agent install --yes</c>.
    /// </summary>
    internal static class AgentTasks
    {
        public const string ResidentName = "OpenMAC Agent";
        public const string LogonName = "OpenMAC Agent Logon";
        private const int TaskCreateOrUpdate = 6;
        private const int TaskLogonServiceAccount = 5;
        private const int TaskStateRunning = 4;
        private const int TaskStateDisabled = 1;
        private const int ComFileNotFound = unchecked((int)0x80070002);

        internal static string BuildXml(string program, string arguments, bool logon)
        {
            var trigger = logon ? "<LogonTrigger><Enabled>true</Enabled></LogonTrigger>" : "<BootTrigger><Enabled>true</Enabled></BootTrigger>";
            var restart = logon ? string.Empty : "<RestartOnFailure><Interval>PT1M</Interval><Count>999</Count></RestartOnFailure>";
            return "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<RegistrationInfo><Author>OpenMAC</Author><Description>Applies OpenMAC address rules and schedules. Remove it with: omac agent uninstall --yes</Description></RegistrationInfo>"
                + "<Triggers>" + trigger + "</Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable>"
                + "<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled>"
                + "<Hidden>false</Hidden><ExecutionTimeLimit>" + (logon ? "PT10M" : "PT0S") + "</ExecutionTimeLimit><Priority>7</Priority>" + restart + "</Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(program) + "</Command><Arguments>" + SecurityElement.Escape(arguments)
                + "</Arguments><WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(program) ?? string.Empty) + "</WorkingDirectory></Exec></Actions>"
                + "</Task>";
        }

        /// <summary>Why the agent must not be installed from this location, or null when it is safe.</summary>
        public static string? CheckProgram(string program)
        {
            if (!File.Exists(program))
            {
                return "omac.exe was not found next to OpenMAC.exe. Install OpenMAC with its setup program.";
            }

            if (SecureDirectory.FindUnsafeProgramLocation(program) is { } problem)
            {
                return problem + " Install OpenMAC with its setup program (it uses Program Files, which ordinary users cannot change) and run the command again.";
            }

            return null;
        }

        public static void Install(string program)
        {
            var service = Connect();
            var folder = Call(service, "GetFolder", "\\")!;
            Register(folder, ResidentName, BuildXml(program, "agent run --service", logon: false));
            Register(folder, LogonName, BuildXml(program, "agent once --event logon --service", logon: true));
            var task = Call(folder, "GetTask", ResidentName)!;
            Call(task, "Run", (object?)null);
        }

        public static void Uninstall()
        {
            var service = Connect();
            var folder = Call(service, "GetFolder", "\\")!;
            foreach (var name in new[] { ResidentName, LogonName })
            {
                try
                {
                    var task = Call(folder, "GetTask", name)!;
                    if (Get(task, "State") is int state && state == TaskStateRunning)
                    {
                        Call(task, "Stop", 0);
                    }

                    Call(folder, "DeleteTask", name, 0);
                }
                catch (TargetInvocationException ex) when (IsMissingTask(ex))
                {
                    // Already removed.
                }
            }
        }

        public static void StopResident()
        {
            var service = Connect();
            var folder = Call(service, "GetFolder", "\\")!;
            var task = Call(folder, "GetTask", ResidentName)!;
            if (Get(task, "State") is int state && state == TaskStateRunning)
            {
                Call(task, "Stop", 0);
            }
        }

        public static void StartResident()
        {
            var service = Connect();
            var folder = Call(service, "GetFolder", "\\")!;
            var task = Call(folder, "GetTask", ResidentName)!;
            Call(task, "Run", (object?)null);
        }

        public static IReadOnlyDictionary<string, AgentTaskStatus> Query()
        {
            var result = new Dictionary<string, AgentTaskStatus>();
            object folder;
            try
            {
                folder = Call(Connect(), "GetFolder", "\\")!;
            }
            catch (Exception ex) when (ex is COMException || ex is TargetInvocationException || ex is InvalidComObjectException || ex is TypeLoadException)
            {
                Diagnostics.Debug("task_scheduler_unavailable", ("detail", ex.Message));
                return result;
            }

            foreach (var name in new[] { ResidentName, LogonName })
            {
                var status = new AgentTaskStatus();
                try
                {
                    var task = Call(folder, "GetTask", name)!;
                    var state = Get(task, "State") is int value ? value : 0;
                    status.Installed = true;
                    status.Enabled = Get(task, "Enabled") is bool enabled ? enabled : state != TaskStateDisabled;
                    status.Running = state == TaskStateRunning;
                    status.LastRun = Get(task, "LastRunTime") is DateTime last && last.Year > 1999 ? last : (DateTime?)null;
                    status.LastResult = Get(task, "LastTaskResult") as int?;
                    status.Program = ReadProgram(task);
                }
                catch (TargetInvocationException ex) when (IsMissingTask(ex))
                {
                    // Not installed.
                }

                result[name] = status;
            }

            return result;
        }

        /// <summary>The program the task's first action runs. IActionCollection.Item is an indexed property, not a method.</summary>
        private static string? ReadProgram(object task)
        {
            try
            {
                var actions = Get(Get(task, "Definition")!, "Actions");
                if (actions is null || !(Get(actions, "Count") is int count) || count < 1)
                {
                    return null;
                }

                var first = actions.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, actions, new object[] { 1 });
                return first is null ? null : Get(first, "Path") as string;
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is COMException || ex is MissingMethodException)
            {
                Diagnostics.Debug("task_program_unreadable", ("detail", ex.GetBaseException().Message));
                return null;
            }
        }

        private static void Register(object folder, string name, string xml)
            => Call(folder, "RegisterTask", name, xml, TaskCreateOrUpdate, "SYSTEM", null, TaskLogonServiceAccount, null);

        /// <summary>The task is not there: the scheduler reports HRESULT 0x80070002, which .NET surfaces as FileNotFoundException.</summary>
        internal static bool IsMissingTask(TargetInvocationException ex)
            => ex.InnerException is FileNotFoundException || (ex.InnerException is COMException com && com.ErrorCode == ComFileNotFound);

        private static object Connect()
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new DzmacException("Windows Task Scheduler is not available.");
            var service = Activator.CreateInstance(type)!;
            Call(service, "Connect");
            return service;
        }

        private static object? Call(object target, string name, params object?[] args)
            => target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);

        private static object? Get(object target, string name)
            => target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);
    }
}
