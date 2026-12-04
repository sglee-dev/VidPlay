using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace VidPlay.App;

/// <summary>
/// 플레이어를 하나만 띄우기 (설정 '프로그램 여러 개 실행' 이 꺼져 있을 때 — 기본).
/// 먼저 뜬 플레이어가 이름 있는 Mutex 를 쥐고 파이프(이 사용자만 접속 가능)로 기다린다.
/// 뒤에 실행된 것은 자기 인수(열 파일 · 링크)를 그 파이프로 넘기고 끝난다 → 먼저 뜬 플레이어가 앞으로 나와 그 파일을 연다.
/// 먼저 뜬 플레이어가 답하지 않으면(업데이트로 닫히는 중 등) 그것이 끝나기를 기다렸다가 스스로 뜬다 — 업데이트 뒤 플레이어가 안 뜨는 일이 없게.
/// 개발 빌드는 이름이 달라 설치본과 서로 엮이지 않는다.
/// </summary>
internal static class SingleInstance
{
#if DEBUG
    private const string Kind = "Dev";
#else
    private const string Kind = "App";
#endif
    private static readonly string Id = $"VidPlay.Player.{Kind}.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
    private static string MutexName => @"Local\" + Id;
    private static string PipeName => Id;

    private static Mutex? _mutex;

    /// <summary>이 프로세스가 '첫 플레이어' 가 되면 true (Mutex 를 앱이 끝날 때까지 쥔다).</summary>
    public static bool TryBecomePrimary()
    {
        var m = new Mutex(initiallyOwned: true, MutexName, out bool created);
        if (created) { _mutex = m; return true; }
        m.Dispose();
        return false;
    }

    /// <summary>첫 플레이어가 끝나기를(Mutex 가 풀리기를) 기다렸다가 첫 플레이어가 된다. 시간 안에 못 되면 false.</summary>
    public static bool WaitBecomePrimary(TimeSpan timeout)
    {
        var m = new Mutex(initiallyOwned: false, MutexName);
        try
        {
            if (m.WaitOne(timeout)) { _mutex = m; return true; }
        }
        catch (AbandonedMutexException) { _mutex = m; return true; }   // 앞 플레이어가 갑자기 끝남 → 이어받음
        m.Dispose();
        return false;
    }

    /// <summary>첫 플레이어에게 인수를 넘긴다. 받았다는 답을 받으면 true.</summary>
    public static bool SendToPrimary(string[] args, TimeSpan timeout)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect((int)timeout.TotalMilliseconds);
            var data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args) + "\n");
            pipe.Write(data);
            pipe.Flush();
            var buf = new byte[8];
            var readTask = pipe.ReadAsync(buf, 0, buf.Length);
            return readTask.Wait(timeout) && readTask.Result > 0 && buf[0] == (byte)'o';
        }
        catch { return false; }
    }

    /// <summary>첫 플레이어: 뒤에 실행된 것이 보내는 인수를 받는다 (뒤에서, 앱이 끝날 때까지).</summary>
    public static void StartServer(Action<string[]> onArgs)
    {
        if (_mutex == null) return;
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    pipe.WaitForConnection();
                    using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                    var line = reader.ReadLine();
                    var args = string.IsNullOrEmpty(line) ? Array.Empty<string>() : JsonSerializer.Deserialize<string[]>(line) ?? Array.Empty<string>();
                    pipe.Write("ok"u8);
                    pipe.Flush();
                    if (OperatingSystem.IsWindows()) try { pipe.WaitForPipeDrain(); } catch { }
                    Program.Log($"[single] received {args.Length} arg(s) from another launch");
                    onArgs(args);
                }
                catch (Exception ex) { Program.Log("[single] " + ex.Message); Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "VidPlay single instance" };
        t.Start();
    }
}
