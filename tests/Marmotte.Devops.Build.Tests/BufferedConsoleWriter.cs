using System.Text;

namespace Marmotte.Devops.Build.Tests;

// Models a redirected destination that only exposes pending text when the writer is flushed.
internal sealed class BufferedConsoleWriter : TextWriter
{
    private readonly object _gate = new();
    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _visible = new();

    public override Encoding Encoding => Encoding.UTF8;

    internal string Output
    {
        get { lock (_gate) return _visible.ToString(); }
    }

    public override void Write(char value)
    {
        lock (_gate) _pending.Append(value);
    }

    public override void Write(string? value)
    {
        lock (_gate) _pending.Append(value);
    }

    public override void Flush()
    {
        lock (_gate)
        {
            _visible.Append(_pending);
            _pending.Clear();
        }
    }
}
