using Spectre.Console;
using Spectre.Console.Rendering;

namespace Marmotte.Devops;

/// <summary>
/// Displays the Marmotte.Devops mascot and title in the console.
/// </summary>
public static class Banner
{
    /// <summary>
    /// Writes the simplified mascot image with a large Figlet title on its right.
    /// Uses an ASCII marmot when ANSI colors or Unicode are unavailable.
    /// Stacks the title below the mascot in narrow terminals, using plain text if needed.
    /// </summary>
    /// <param name="maxWidth">The maximum image width in terminal columns.</param>
    /// <example>
    /// <code>
    /// Banner.Show();
    /// </code>
    /// </example>
    public static void Show(int maxWidth = 32)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);

        var console = AnsiConsole.Console;
        var capabilities = console.Profile.Capabilities;
        var consoleWidth = console.Profile.Width;
        var options = RenderOptions.Create(console);
        IRenderable mascot = capabilities.Ansi && capabilities.Unicode && capabilities.ColorSystem != ColorSystem.NoColors
            ? CreateMascot(Math.Min(maxWidth, consoleWidth))
            : CreateAsciiMascot();
        // Render Figlet once without wrapping before measuring its compact lettering.
        IRenderable figlet = new FigletText("Marmotte.Devops").Smushed();
        var lettering = string.Concat(figlet.Render(options, int.MaxValue).Select(segment => segment.Text))
            .TrimEnd('\r', '\n');
        IRenderable title = new Text(lettering, new Style(Color.Cyan1));

        var titleWidth = title.Measure(options, int.MaxValue).Max;
        var mascotWidth = mascot.Measure(options, consoleWidth).Max;
        const int gap = 3;

        console.WriteLine();
        if (titleWidth <= consoleWidth - mascotWidth - gap)
        {
            var mascotHeight = Segment.SplitLines(mascot.Render(options, mascotWidth)).Count;
            var grid = new Grid()
                .AddColumn(new GridColumn { Width = mascotWidth, Padding = new Padding(0, 0, gap, 0) })
                .AddColumn(new GridColumn { Width = titleWidth, Padding = new Padding(0) });
            grid.AddRow(mascot, Align.Left(title, VerticalAlignment.Middle).Height(mascotHeight));
            console.Write(grid);
        }
        else
        {
            console.Write(mascot);
            console.WriteLine();
            if (titleWidth <= consoleWidth)
                console.Write(title);
            else
                console.MarkupLine("[bold cyan]Marmotte.Devops[/]");
        }

        console.WriteLine();
        AnsiConsole.WriteLine();
    }

    private static Markup CreateAsciiMascot() => new("""
        [cyan]       _       _
              (o)_____(o)
              /         \
             |   o   o   |
             |    [white]_^_[/]    |
             |  [white]\_||_/[/]   |
              \  [white]'--'[/]  /
               '-------'[/]
        [red]       /==[white]+[/]====\__
              /___/ |____/[/]
        """);

    private static Canvas CreateMascot(int maxWidth)
    {
        using var stream = typeof(Banner).Assembly.GetManifestResourceStream("Marmotte.Devops.Mascot")
            ?? throw new InvalidOperationException("The embedded Marmotte.Devops mascot was not found.");
        using var reader = new BinaryReader(stream);

        // Generated from the PNG: little-endian width and height, then row-major RGBA pixels.
        var canvas = new Canvas(reader.ReadInt32(), reader.ReadInt32()) { MaxWidth = maxWidth };
        for (var y = 0; y < canvas.Height; y++)
        {
            for (var x = 0; x < canvas.Width; x++)
            {
                var red = reader.ReadByte();
                var green = reader.ReadByte();
                var blue = reader.ReadByte();
                var alpha = reader.ReadByte();
                if (alpha >= 128)
                    canvas.SetPixel(x, y, new Color(red, green, blue));
            }
        }

        return canvas;
    }
}
