using LibVLCSharp.Shared;
using System.Globalization;

namespace LINL.Services;

public sealed class AudioPlayer : IDisposable
{
    private LibVLC? _libVlc;
    private MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;
    private bool _disposed;
    private bool _switching;
    private float _rate = 1.0f;
    private int _volume = 80;

    public AudioPlayer()
    {
        try
        {
            Core.Initialize();
            _libVlc = new LibVLC("--no-video", "--quiet", "--no-media-library");
            _mediaPlayer = new MediaPlayer(_libVlc);
            _mediaPlayer.EndReached += OnEndReached;
            _mediaPlayer.EncounteredError += OnEncounteredError;
            _mediaPlayer.Volume = _volume;
        }
        catch (Exception ex)
        {
            InitializationError = ex.Message;
        }
    }

    public event EventHandler? PlaybackEnded;
    public event EventHandler<string>? PlaybackError;

    public string? InitializationError { get; }
    public bool IsAvailable => _mediaPlayer is not null;

    public bool IsPlaying => _mediaPlayer?.IsPlaying == true;
    public long LengthMilliseconds => _mediaPlayer?.Length ?? 0;
    public long TimeMilliseconds => _mediaPlayer?.Time ?? 0;
    public bool IsSeekable => _mediaPlayer?.IsSeekable == true;

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            if (_mediaPlayer is not null)
                _mediaPlayer.Volume = _volume;
        }
    }

    public float Rate
    {
        get => _rate;
        set
        {
            _rate = Math.Clamp(value, 0.25f, 4.0f);
            if (_mediaPlayer is not null)
                _mediaPlayer.SetRate(_rate);
        }
    }

    public void PlayFile(string path, double startSeconds = 0)
    {
        if (_mediaPlayer is null || _libVlc is null)
            return;

        try
        {
            _switching = true;
            _mediaPlayer.Stop();
            _currentMedia?.Dispose();
            _currentMedia = new Media(_libVlc, path, FromType.FromPath);
            if (startSeconds > 0.2)
            {
                _currentMedia.AddOption(
                    ":start-time=" + startSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            }

            _mediaPlayer.Play(_currentMedia);
            _mediaPlayer.Volume = _volume;
            _mediaPlayer.SetRate(_rate);
        }
        finally
        {
            _switching = false;
        }
    }

    public void Pause()
    {
        if (_mediaPlayer is not null)
            _mediaPlayer.SetPause(true);
    }

    public void Resume()
    {
        if (_mediaPlayer is not null)
            _mediaPlayer.SetPause(false);
    }

    public void Stop()
    {
        if (_mediaPlayer is null)
            return;

        try
        {
            _switching = true;
            _mediaPlayer.Stop();
        }
        finally
        {
            _switching = false;
        }
    }

    public void SeekTo(TimeSpan position)
    {
        if (_mediaPlayer is null)
            return;

        var milliseconds = (long)Math.Clamp(position.TotalMilliseconds, 0, Math.Max(0, LengthMilliseconds));
        _mediaPlayer.Time = milliseconds;
    }

    public void SeekBy(TimeSpan delta)
    {
        if (_mediaPlayer is null)
            return;

        SeekTo(TimeSpan.FromMilliseconds(TimeMilliseconds + delta.TotalMilliseconds));
    }

    private void OnEndReached(object? sender, EventArgs e)
    {
        if (_switching || _disposed)
            return;

        PlaybackEnded?.Invoke(this, EventArgs.Empty);
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        if (!_switching && !_disposed)
            PlaybackError?.Invoke(this, "音频无法播放，请检查文件是否损坏或格式是否受支持。");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_mediaPlayer is not null)
        {
            _mediaPlayer.EndReached -= OnEndReached;
            _mediaPlayer.EncounteredError -= OnEncounteredError;
            _mediaPlayer.Stop();
            _mediaPlayer.Dispose();
            _mediaPlayer = null;
        }

        _currentMedia?.Dispose();
        _currentMedia = null;
        _libVlc?.Dispose();
        _libVlc = null;
    }
}
