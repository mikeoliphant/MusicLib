using Android.Runtime;
using Android.Views;
using MusicLib;
using MusicUI;
using UILayout;

namespace AndroidPlayer
{
    [Activity(Label = "@string/app_name",
        Icon = "@mipmap/ic_launcher",
        Banner = "@drawable/banner",
        MainLauncher = true
        )]
    [IntentFilter(
        actions: new string[] { "android.intent.action.MAIN" },
        Categories = new string[] { "android.intent.category.LEANBACK_LAUNCHER" })]
    public class MainActivity : Activity
    {
        LayoutView layoutView;
        SongPlayContext playContext;
        MainInterface mainInterface;

        public override bool OnKeyDown([GeneratedEnum] Keycode keyCode, KeyEvent? e)
        {
            if (e.KeyCode == Keycode.DpadRight)
            {
                Task.Run(playContext.NextSong);

                return true;
            }
            else if (e.KeyCode == Keycode.DpadDown)
            {
                mainInterface.BlacklistCurrentPhoto();

                return true;
            }

            return false;
        }

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            
            this.ActionBar?.Hide();

            SkiaLayout layout = new SkiaLayout();

            layoutView = new LayoutView(this, layout);

            SetContentView(layoutView);

            SMBFileProvider provider = new SMBFileProvider(@"smb://USBDISK/Share/MusicNew", "WORKGROUP", Secrets.SMBUser, Secrets.SMBPassword);

            playContext = new AndroidSongPlayContext(provider);

            layout.RootUIElement = mainInterface = new MainInterface(playContext);
        }
    }
}