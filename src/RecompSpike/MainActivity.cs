using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace RecompSpike;

[Activity(Label = "Recomp Spike", MainLauncher = true, Theme = "@android:style/Theme.Material.NoActionBar")]
public class MainActivity : Activity
{
    private TextView _log = null!;
    private Button _run = null!;
    private Button _copy = null!;
    private string _result = "";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(32, 32, 32, 32);

        var title = new TextView(this) { Text = "Recomp Spike 0.1.0\nTes compile C# ~6 MB pakai Roslyn di HP ini.\nColok charger, jangan tutup aplikasi selama tes.", TextSize = 18 };
        root.AddView(title);

        _run = new Button(this) { Text = "Run spike" };
        _run.Click += async (_, _) => await RunSpikeAsync();
        root.AddView(_run);

        _copy = new Button(this) { Text = "Copy hasil", Enabled = false };
        _copy.Click += (_, _) =>
        {
            var cm = (ClipboardManager)GetSystemService(ClipboardService)!;
            cm.PrimaryClip = ClipData.NewPlainText("recomp-spike", _result);
            Toast.MakeText(this, "Hasil disalin", ToastLength.Short)?.Show();
        };
        root.AddView(_copy);

        var scroll = new ScrollView(this);
        _log = new TextView(this) { Text = "Siap. Tap Run spike.", TextSize = 13 };
        _log.SetTypeface(Android.Graphics.Typeface.Monospace, Android.Graphics.TypefaceStyle.Normal);
        scroll.AddView(_log);
        root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        SetContentView(root);
    }

    private async Task RunSpikeAsync()
    {
        _run.Enabled = false;
        _copy.Enabled = false;
        _log.Text = "";
        try
        {
            string cacheDir = CacheDir!.AbsolutePath;
            string refPath = Path.Combine(cacheDir, "netstandard.dll");
            using (var asset = Assets!.Open("ref/netstandard.dll"))
            using (var fs = File.Create(refPath))
                await asset.CopyToAsync(fs);

            _result = await Task.Run(() => SpikeRunner.RunAsync(cacheDir, refPath, line =>
                RunOnUiThread(() => _log.Text += line + "\n")));
        }
        catch (Exception ex)
        {
            _result = "SPIKE FAIL (exception):\n" + ex;
            _log.Text += "\n" + _result;
        }
        finally
        {
            _run.Enabled = true;
            _copy.Enabled = true;
        }
    }
}
