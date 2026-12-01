using System.IO;
using System.Net.Http;
using MusicLib;
using SkiaSharp;
using UILayout;

namespace MusicUI
{
    // Changes to the elements are made on the UI thread, in HandleInput (the layout calls it every update): the song
    // changes on the player's and the web server's threads, and photos load on a task, so those only leave word here.
    public class MainInterface : Dock
    {
        public SongPlayContext PlayContext { get; private set; }

        OutlinedText songTitleText;
        OutlinedText songArtistText;
        OutlinedText timeText;
        UIElementWrapper splashWrapper;
        SongData lastSongData = null;
        UnsplashSearchResponse currentPhotos;
        int currentPhotoIndex = 0;
        HttpClient httpClient = new HttpClient();
        Random random = new();
        volatile bool needPhotoSkip = false;
        volatile bool displayChanged = false;
        readonly object photoLock = new object();
        UIImage? pendingPhoto;

        public MainInterface(SongPlayContext playContext)
        {
            PlayContext = playContext;

            // Sizes in layout units (a TV is about 960x540 of them): half the pixel sizes the UI was designed with, as Android
            // TVs draw apps at 1080p with a density of 2
            UIFont font = new UIFont { Typeface = SKTypeface.FromFamilyName("Arial", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright), TextSize = 24 };

            PlayContext.SongChanged += PlayContext_SongChanged;

            BackgroundColor = UIColor.Black;

            splashWrapper = new UIElementWrapper { HorizontalAlignment = EHorizontalAlignment.Stretch, VerticalAlignment = EVerticalAlignment.Stretch };
            Children.Add(splashWrapper);

            Dock uiDock = new Dock { Margin = 10 };
            Children.Add(uiDock);

            VerticalStack songInfoStack = new VerticalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                VerticalAlignment = EVerticalAlignment.Bottom,
                ChildSpacing = 10
            };

            uiDock.Children.Add(songInfoStack);

            songTitleText = new OutlinedText { TextFont = font };
            songArtistText = new OutlinedText { TextFont = font };

            songInfoStack.Children.Add(songTitleText);
            songInfoStack.Children.Add(songArtistText);

            timeText = new OutlinedText
            {
                TextFont = font,
                HorizontalAlignment = EHorizontalAlignment.Right,
                VerticalAlignment = EVerticalAlignment.Top
            };

            uiDock.Children.Add(timeText);

            try
            {
                using (StreamReader reader = new StreamReader(PlayContext.SongFileProvider.GetInputStream("Blacklist.txt")))
                {
                    string blacklist = reader.ReadToEnd();

                    UnsplashClient.UserBlacklist.Clear();

                    foreach (string user in blacklist.Split(','))
                    {
                        UnsplashClient.UserBlacklist.Add(user);
                    }
                }
            }
            catch { }

            UpdateDisplay();

            Task.Run(CycleImages);
        }

        async Task CycleImages()
        {
            if (PlayContext.CurrentSong == null)
            {
                await PlayContext.SetPlaylist("rockish_new");

                displayChanged = true;
            }

            while (true)
            {
                for (int i = 0; i < 30; i++)
                {
                    if (needPhotoSkip)
                    {
                        needPhotoSkip = false;

                        break;
                    }

                    if (PlayContext.CurrentSong != lastSongData)
                    {
                        lastSongData = PlayContext.CurrentSong;

                        currentPhotos = await GetSplashPhotos();

                        currentPhotoIndex = 0;

                        break;
                    }

                    await Task.Delay(1000);
                }

                if ((currentPhotos != null) && (currentPhotos.Results.Count > 0))
                {
                    try
                    {
                        // The photo at the screen's size in pixels
                        Layout layout = Layout.Current;

                        int width = (int)Math.Ceiling(layout.Bounds.Width * layout.TotalScale);
                        int height = (int)Math.Ceiling(layout.Bounds.Height * layout.TotalScale);

                        using (Stream photoStream = await GetSplashPhotoStream(currentPhotos.Results[currentPhotoIndex], width, height))
                        {
                            if (photoStream != null)
                            {
                                UIImage photo = new UIImage(photoStream);

                                lock (photoLock)
                                {
                                    // One the UI hasn't shown yet is dropped
                                    pendingPhoto?.Bitmap.Dispose();

                                    pendingPhoto = photo;
                                }
                            }
                        }

                        currentPhotoIndex++;

                        if (currentPhotoIndex == currentPhotos.Results.Count)
                            currentPhotoIndex = 0;
                    }
                    catch (Exception ex)
                    {

                    }
                }
            }
        }

        public async Task<UnsplashSearchResponse> GetSplashPhotos()
        {
            var client = new UnsplashClient(Secrets.UnsplashAccessKey);

            return await client.SearchPhotos(PlayContext.CurrentSong.Title);
        }

        public async Task<Stream> GetSplashPhotoStream(Photo photo, int width, int height)
        {
            return await httpClient.GetStreamAsync(photo.Urls.Raw + $"&w={width}&h={height}&fit=crop");
        }

        private void PlayContext_SongChanged(object? sender, EventArgs e)
        {
            displayChanged = true;
        }

        public void BlacklistCurrentPhoto()
        {
            if (currentPhotoIndex > 0)
            {
                try
                {
                    string userName = currentPhotos.Results[currentPhotoIndex - 1].User.Username;

                    if (!UnsplashClient.UserBlacklist.Contains(userName))
                    {
                        UnsplashClient.UserBlacklist.Add(userName);

                        PlayContext.SongFileProvider.WriteTextToFile(string.Join(',', UnsplashClient.UserBlacklist), "Blacklist.txt");
                    }

                    needPhotoSkip = true;
                }
                catch { }
            }
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            ShowPendingPhoto();

            if (displayChanged || (timeText.Text != GetTimeText()))
            {
                displayChanged = false;

                UpdateDisplay();
            }
        }

        void ShowPendingPhoto()
        {
            UIImage? photo;

            lock (photoLock)
            {
                photo = pendingPhoto;
                pendingPhoto = null;
            }

            if (photo == null)
                return;

            var oldChild = splashWrapper.Child as ImageElement;

            splashWrapper.Child = new ImageElement(photo)
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch
            };

            splashWrapper.UpdateContentLayout();

            Layout.Current.AddDirtyRect(Layout.Current.Bounds);

            if (oldChild != null)
                oldChild.Image.Bitmap.Dispose();
        }

        static string GetTimeText()
        {
            return DateTime.Now.ToString("h:mmtt").ToLower();
        }

        public void UpdateDisplay()
        {
            SongData currentSong = PlayContext.CurrentSong;

            if (currentSong == null)
            {
                songTitleText.Text = "";
                songArtistText.Text = "";
            }
            else
            {
                songTitleText.Text = currentSong.Title;
                songArtistText.Text = $"{currentSong.Artist} - {currentSong.Album}";

                if (currentSong.Year > 0)
                {
                    songArtistText.Text += $" ({currentSong.Year})";
                }
            }

            timeText.Text = GetTimeText();

            UpdateContentLayout();

            Layout.Current.AddDirtyRect(ContentBounds);
        }

        public override bool HandleTouch(in Touch touch)
        {
            if (touch.TouchState == ETouchState.Pressed)
            {
                Task.Run(PlayContext.NextSong);
            }

            return true;
        }
    }

    public class OutlinedText : TextBlock
    {
        public UIColor OutlineColor { get; set; } = UIColor.Black;
        // In pixels: whole pixels at any scale
        public float OutlinePixels { get; set; } = 2.0f;

        protected override void DrawContents()
        {
            float outlineSize = OutlinePixels / Layout.Current.TotalScale;

            for (float yOffset = -outlineSize; yOffset <= outlineSize; yOffset += outlineSize)
            {
                for (float xOffset = -outlineSize; xOffset <= outlineSize; xOffset += outlineSize)
                {
                    Layout.Current.GraphicsContext.DrawText(Text, TextFont, ContentBounds.X + xOffset, ContentBounds.Y + yOffset, OutlineColor);

                }
            }

            Layout.Current.GraphicsContext.DrawText(Text, TextFont, ContentBounds.X, ContentBounds.Y, TextColor);
        }

    }
}
