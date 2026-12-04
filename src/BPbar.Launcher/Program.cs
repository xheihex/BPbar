// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace BPbar.Launcher;

internal static class Program
{
    private static int Main(string[] args)
    {
        DirectoryInfo temporary = null;
        try
        {
            temporary = Directory.CreateTempSubdirectory("BPbar-");
            using (Stream archive = typeof(Program).Assembly.GetManifestResourceStream("BPbar.Payload.zip")
                ?? throw new InvalidDataException("缺少内嵌的 BPbar 程序包。"))
            {
                ZipFile.ExtractToDirectory(archive, temporary.FullName);
            }

            var start = new ProcessStartInfo(Path.Combine(temporary.FullName, "BPbar-WinUI.exe"))
            {
                WorkingDirectory = temporary.FullName,
                UseShellExecute = false
            };
            start.ArgumentList.Add("--bpbar-launcher");
            start.ArgumentList.Add(Environment.ProcessPath);
            foreach (string argument in args) start.ArgumentList.Add(argument);

            using var child = Process.Start(start);
            child.WaitForExit();
            return child.ExitCode;
        }
        catch (Exception error)
        {
            if (Array.IndexOf(args, "--devices") >= 0 || Array.IndexOf(args, "--snapshot") >= 0)
                Console.Error.WriteLine(error.Message);
            else
                MessageBoxW(IntPtr.Zero, error.Message, "BPbar 启动失败", 0x10);
            return 1;
        }
        finally
        {
            // An external file lock must not change the application's diagnostic exit code.
            try { temporary?.Delete(recursive: true); }
            catch (IOException error) { Console.Error.WriteLine(error.Message); }
            catch (UnauthorizedAccessException error) { Console.Error.WriteLine(error.Message); }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
