using MusicLib;
using MusicUI;
using UILayout;

namespace DesktopPlayer
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            SkiaLayout layout = new SkiaLayout();

            // The size of a TV in layout units
            using var window = new LayoutWindow("MusicLib", 960, 540, layout);

            SMBFileProvider provider = new SMBFileProvider(@"smb://USBDISK/Share/MusicNew", "WORKGROUP", Secrets.SMBUser, Secrets.SMBPassword);

            DesktopSongPlayContext playContext = new(provider);

            layout.RootUIElement = new MainInterface(playContext);

            window.Run();
        }
    }
}
