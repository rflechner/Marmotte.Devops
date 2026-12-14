using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Marmotte.VisualStudio;

internal partial class MarmotteTrail : UserControl
{
    private bool running;

    public MarmotteTrail()
    {
        InitializeComponent();
        Mascot.Source = MarmotteArt.Mascot;
        IsVisibleChanged += (_, _) => Animate();
        SizeChanged += (_, e) =>
        {
            double height = e.NewSize.Height;
            double scale = height < 175 ? .625 : height < 300 ? .75 : 1;
            Banner.Height = 96 * scale;
            BannerScale.ScaleX = BannerScale.ScaleY = scale;
            Fade.Margin = new Thickness(0, 0, 180 * scale, 0);
        };
    }

    internal void Update(Run run, int completed)
    {
        Hiker.Source ??= (ImageSource)MarmotteArt.Animation.KeyFrames[0].Value;
        int total = Cards.Items.Count;
        Caption.Text = total == 0 ? "No target selected" :
            run != null && !run.HasResults ? run.Outcome ?? "Starting…" :
            $"{completed} of {total} {(total == 1 ? "step" : "steps")} complete";
        Fraction.ScaleX = total == 0 ? 0 : (double)completed / total;
        bool active = run?.Active == true && !run.Stopping;
        if (running == active) return;
        running = active;
        Animate();
    }

    private void Animate()
    {
        bool play = running && IsVisible && SystemParameters.ClientAreaAnimation;
        Hiker.BeginAnimation(Image.SourceProperty, play ? MarmotteArt.Animation : null);
    }
}
