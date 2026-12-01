
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MusicLib;
using SharpCifs.Netbios;
using SharpCifs.Util.Transport;
using TagLib.Ape;

namespace MusicLib
{
    public class SongPlayContext
    {
        public static string HttpListenUrl = "http://*:8080/";

        public SongIndex SongIndex { get; private set; }
        public FileProvider SongFileProvider { get; private set; }
        public SongData CurrentSong { get; private set; }

        public event EventHandler SongChanged;
        readonly object songLock = new object();

        int currentSongIndex = 0;

        public SongPlayContext(FileProvider songFileProvider)
        {
            this.SongFileProvider = songFileProvider;

            Task.Run(RunHttpServer);
        }

        static bool StartsWith(string str, params string[] words)
        {
            foreach (string word in words)
            {
                if (str.StartsWith(word, StringComparison.InvariantCultureIgnoreCase))
                    return true;
            }

            return false;
        }

        // Moves to the next song (from the start again after the last), and plays it. Song changes come from the player,
        // the UI and the web server, so they're done one at a time; this can wait for one that's loading a song over the
        // network, so don't call it on a UI thread.
        public void NextSong()
        {
            lock (songLock)
            {
                SongIndex index = SongIndex;

                if ((index == null) || (index.Songs.Count == 0))
                    return;

                currentSongIndex = (currentSongIndex + 1) % index.Songs.Count;

                CurrentSong = index.Songs[currentSongIndex];

                PlayCurrentSong();
            }
        }

        // Moves to the next song if the song is still the current one: for the player's events, which shouldn't skip a
        // song someone has just chosen.
        public void NextSongIfCurrent(SongData song)
        {
            lock (songLock)
            {
                if (CurrentSong != song)
                    return;

                NextSong();
            }
        }

        public virtual void PlayCurrentSong()
        {
            SongChanged?.Invoke(this, EventArgs.Empty);
        }

        public virtual void Pause()
        {

        }

        public virtual void Stop()
        {

        }

        public virtual void Play()
        {

        }

        public async Task SetPlaylist(string playlistName)
        {
            SongIndex songIndex = null;

            using (Stream indexStream = SongFileProvider.GetInputStream("index.json"))
            {
                songIndex = SongIndex.ReadFromJson(indexStream);
            }

            // Exclude songs that are too short or too long
            songIndex.Songs = songIndex.Songs.Where(s => (s.PlayTime > 60) && (s.PlayTime < (6 * 60))).ToList();

            Random.Shared.Shuffle(CollectionsMarshal.AsSpan(songIndex.Songs));

            switch (playlistName)
            {
                case "rockish":
                    songIndex.Songs = songIndex.Songs.Where(s => !StartsWith(s.Genre, "Chorus", "Classical", "Blues", "Jazz", "Celtic", "World")).ToList();
                    break;
                case "rockish_new":
                    songIndex.Songs = songIndex.Songs.Where(s => !StartsWith(s.Genre, "Chorus", "Classical", "Blues", "Jazz", "Celtic", "World")).ToList();

                    var last60 = songIndex.Songs.Where(s => (s.DateAdded > DateOnly.FromDateTime(DateTime.Now - TimeSpan.FromDays(60)))).ToList();

                    songIndex.Songs.RemoveAll(s => last60.Contains(s));

                    var last15 = last60.Where(s => (s.DateAdded > DateOnly.FromDateTime(DateTime.Now - TimeSpan.FromDays(15)))).ToList();

                    last60.RemoveAll(s => last15.Contains(s));

                    int insertIndex = 0;

                    foreach (var song in last15)
                    {
                        songIndex.Songs.Insert(insertIndex, song);

                        insertIndex += 2 + Random.Shared.Next(3);
                    }

                    insertIndex = 0;

                    foreach (var song in last60)
                    {
                        insertIndex += 5 + Random.Shared.Next(5);

                        songIndex.Songs.Insert(insertIndex, song);
                    }

                    break;
                case "rock":
                    songIndex.Songs = songIndex.Songs.Where(s =>
                        ((s.Genre == "Rock") || (s.Genre == "Alternative") || (s.Genre == "Alternative Rock") || (s.Genre == "Hard Rock") || (s.Genre == "Grunge") || (s.Genre == "Garage"))
                        && (s.Year > 1965)
                        ).ToList();

                    break;
                case "mellow":
                    songIndex.Songs = songIndex.Songs.Where(s => !StartsWith(s.Genre, "Chorus", "Classical", "Blues", "Jazz", "Celtic", "World", "Hard Rock", "Hip Hop") && !s.Genre.Contains("Punk") && !s.Genre.Contains("Metal")).ToList();
                    break;
            }

            if (songIndex.Songs.Count == 0)
                return;

            lock (songLock)
            {
                SongIndex = songIndex;

                currentSongIndex = 0;

                CurrentSong = SongIndex.Songs[currentSongIndex];

                PlayCurrentSong();
            }
        }

        static void LogServerError(string what, Exception ex)
        {
            Console.WriteLine($"MusicLib web server: {what}: {ex}");
        }

        // The listener is made once and kept. Each request is handled on a task of its own, so a slow one (a song loading
        // over the network) doesn't hold up the others, and a failed one only fails itself. If the listener itself fails,
        // it is closed (freeing the port) and started again.
        async Task RunHttpServer()
        {
            while (true)
            {
                HttpListener httpListener = new HttpListener();

                try
                {
                    httpListener.Prefixes.Add(HttpListenUrl);

                    httpListener.Start();

                    while (true)
                    {
                        HttpListenerContext context = await httpListener.GetContextAsync();

                        _ = Task.Run(() => HandleRequest(context));
                    }
                }
                catch (Exception ex)
                {
                    LogServerError("listener", ex);
                }

                try
                {
                    httpListener.Close();
                }
                catch { }

                await Task.Delay(5000);
            }
        }

        async Task HandleRequest(HttpListenerContext context)
        {
            HttpListenerResponse response = context.Response;

            try
            {
                HttpListenerRequest request = context.Request;

                if (request.HttpMethod == "POST")
                {
                    try
                    {
                        switch (request.Url?.AbsolutePath)
                        {
                            case "/next_song":
                                NextSong();
                                break;

                            case "/playlist":
                                await SetPlaylist(request.QueryString.Get("type") ?? "");
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogServerError(request.Url?.AbsolutePath ?? "POST", ex);
                    }

                    // Back to the page with a GET, so reloading it doesn't post again
                    response.StatusCode = (int)HttpStatusCode.SeeOther;
                    response.RedirectLocation = "/";

                    return;
                }

                byte[] buffer = Encoding.UTF8.GetBytes(GetPage());

                response.ContentLength64 = buffer.Length;
                response.ContentType = "text/html; charset=utf-8";

                await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            }
            catch (Exception ex)
            {
                // Most likely the browser went away
                LogServerError("request", ex);
            }
            finally
            {
                try
                {
                    response.Close();
                }
                catch { }
            }
        }

        string GetPage()
        {
            // What's playing as it is now (a song change replaces these, it doesn't change them)
            SongIndex index = SongIndex;
            SongData song = CurrentSong;
            int current = currentSongIndex;

            static string Html(object value) => WebUtility.HtmlEncode(value?.ToString() ?? "");

            string nowPlaying = (song == null) ? "<h1>Loading...</h1>" : $"""
    <h1>{Html(song.Title)}</h1>
    <h1>{Html(song.Artist)}</h1>
    <h1>{Html(song.Album)} ({song.Year}) - {Html(song.Genre)}</h1>
""";

            string last5 = "<h2>Last 5:</h2>\n";

            if (index != null)
            {
                for (int i = Math.Min(current, index.Songs.Count) - 1; (i >= 0) && (i > (current - 6)); i--)
                {
                    last5 += $"<h3>{Html(index.Songs[i].Artist)} - {Html(index.Songs[i].Title)}</h3>\n";
                }
            }

            return $"""
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <title>Currently Playing</title>
</head>
<body>
{nowPlaying}
    <form method="post">
        <button formaction="/next_song" type="submit">Next Song</button>
        <button formaction="/playlist?type=rockish" type="submit">Rockish</button>
        <button formaction="/playlist?type=rockish_new" type="submit">Rockish New</button>
        <button formaction="/playlist?type=rock" type="submit">Rock Only</button>
        <button formaction="/playlist?type=mellow" type="submit">Mellow</button>
    </form>
    {last5}
  </body>
</html>
""";
        }
    }
}
