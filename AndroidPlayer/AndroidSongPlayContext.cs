using Android.Media;
using MusicLib;
using SkiaSharp;

namespace AndroidPlayer
{
    public class StreamMediaDataSource : MediaDataSource, TagLib.File.IFileAbstraction
    {
        System.IO.Stream sourceStream;
        object _lock = new object();
        BufferedStream bufferedStream;


        public StreamMediaDataSource(System.IO.Stream sourceStream)
        {
            if (!sourceStream.CanSeek)
                throw new ArgumentException("The provided stream must be seekable.", nameof(sourceStream));

            this.sourceStream = sourceStream;

            bufferedStream = new BufferedStream(sourceStream, 128 * 1024);
        }

        // Android queries this to know how large the resource is (in bytes)
        public override long Size => sourceStream.Length;

        public string Name { get; set;  }

        public System.IO.Stream ReadStream => bufferedStream;

        public System.IO.Stream WriteStream => sourceStream;

        // Android invokes this method repeatedly to pull audio binary chunks
        public override int ReadAt(long position, byte[] buffer, int offset, int size)
        {
            lock (_lock)
            {
                try
                {
                    // Ensure the underlying stream matches Android's read head position
                    if (sourceStream.Position != position)
                    {
                        sourceStream.Seek(position, SeekOrigin.Begin);
                    }

                    // Read directly from the .NET stream into Android's buffer wrapper
                    int bytesRead = sourceStream.Read(buffer, offset, size);

                    // Return -1 if End-of-Stream is encountered, otherwise return byte count
                    return bytesRead == 0 ? -1 : bytesRead;
                }
                catch (Exception)
                {
                    return -1; // Notify MediaPlayer that an unrecoverable stream read failure occurred
                }
            }
        }

        public override void Close()
        {
            lock (_lock)
            {
                sourceStream?.Dispose();
            }
        }

        public void CloseStream(System.IO.Stream stream)
        {
            //sourceStream.Flush();
        }
    }

    public class AndroidSongPlayContext : SongPlayContext
    {
        Android.Media.MediaPlayer player;

        // The player is used from the thread changing the song and from its own events (on the UI thread): its calls are
        // made under this lock. Each song played gets a new generation, so the events of a song that has since been
        // replaced do nothing.
        readonly object playerLock = new object();
        int playGeneration;
        int startedGeneration;

        public AndroidSongPlayContext(FileProvider fileProvider)
            : base(fileProvider)
        {
            player = new();

            var audioAttributes = new AudioAttributes.Builder()
                .SetContentType(AudioContentType.Music)
                .SetUsage(AudioUsageKind.Media)
                .Build();

            player.SetAudioAttributes(audioAttributes);

            player.Completion += Player_Completion;
            player.Error += Player_Error;
        }

        // The current song finished playing: on to the next one (off the UI thread: it loads over the network). A
        // completion from before the current song started is a replaced song's, and ignored.
        private void Player_Completion(object? sender, EventArgs e)
        {
            SongData song;

            lock (playerLock)
            {
                if (startedGeneration != playGeneration)
                    return;

                song = CurrentSong;
            }

            Task.Run(() => NextSongIfCurrent(song));
        }

        // A song that can't be played is skipped. Handled, so the player doesn't report a completion as well.
        private void Player_Error(object? sender, Android.Media.MediaPlayer.ErrorEventArgs e)
        {
            e.Handled = true;

            SongData song = CurrentSong;

            Console.WriteLine($"MusicLib player: error {e.What} ({e.Extra}) playing {song?.FileName}");

            if (song == null)
                return;

            Task.Run(() => NextSongIfCurrent(song));
        }

        public override void PlayCurrentSong()
        {
            base.PlayCurrentSong();

            int generation;

            // The song playing stops now. Reset is allowed in every state (Stop isn't: on a player that has nothing
            // loaded it's an error).
            lock (playerLock)
            {
                generation = ++playGeneration;

                player.Reset();
            }

            try
            {
                StreamMediaDataSource mp3Stream = new StreamMediaDataSource(SongFileProvider.GetInputStream(CurrentSong.FileName))
                {
                    Name = CurrentSong.FileName
                };

                //{

                //    string tempPath = Path.Combine(Android.App.Application.Context.CacheDir.Path, "temp" + Path.GetExtension(CurrentSong.FileName));

                //    using (var fileStream = File.Create(tempPath))
                //    {
                //        mp3Stream.CopyTo(fileStream);
                //    }
                //}

                var tagFile = TagLib.File.Create(mp3Stream);

                float dbGain = (float)tagFile.Tag.ReplayGainTrackGain;

                float dbOffset = -11;

                lock (playerLock)
                {
                    if (!double.IsNaN(dbGain))
                    {
                        float linearGain = (float)Math.Pow(10, ((dbGain + dbOffset) / 20));

                        player.SetVolume(linearGain, linearGain);
                    }

                    player.SetDataSource(mp3Stream);

                    EventHandler? prepared = null;

                    // Starts a second after it's ready, unless another song has been asked for since
                    prepared = async (sender, e) =>
                    {
                        player.Prepared -= prepared;

                        await Task.Delay(1000);

                        lock (playerLock)
                        {
                            if (generation != playGeneration)
                                return;

                            startedGeneration = generation;

                            player.Start();
                        }
                    };

                    player.Prepared += prepared;
                    player.PrepareAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"MusicLib player: can't play {CurrentSong?.FileName}: {ex}");
            }
        }

        public override void Stop()
        {
            base.Stop();

            lock (playerLock)
            {
                playGeneration++;

                player.Reset();
            }
        }

        public override void Play()
        {
            base.Play();

            lock (playerLock)
            {
                player.Start();
            }
        }

        public override void Pause()
        {
            base.Pause();

            lock (playerLock)
            {
                player.Pause();
            }
        }
    }
}
