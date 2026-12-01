using System.Collections.ObjectModel;
using System.Timers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Plugin.Maui.Audio;
using Yuzo.Models;

namespace Yuzo.Services;

public partial class PlaybackService : ObservableObject
{
    private readonly IAudioManager _audioManager;
    private readonly LibraryRepository _repository;

    private IAudioPlayer? _player;
    private System.Timers.Timer? _positionTimer;

    private List<Track> _originalQueue = new();
    private int _currentIndex = -1;

    public List<Track> Queue { get; private set; } = new();
    public ObservableCollection<Track> QueueItems { get; private set; } = new();

    public int CurrentIndex
    {
        get => _currentIndex;
        private set
        {
            if (_currentIndex == value)
                return;

            _currentIndex = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private Track? currentTrack;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private double position;
    [ObservableProperty] private double duration;
    [ObservableProperty] private double volume = 1;
    [ObservableProperty] private bool isShuffleEnabled;
    [ObservableProperty] private string repeatMode = "Off";

    // UI state to stop the timer from fighting the user's slider drag
    [ObservableProperty] private bool isDragging;

    // Auto-generated change notifications for the text labels
    public string PositionText => TimeSpan.FromSeconds(Position).ToString(@"m\:ss");
    public string DurationText => TimeSpan.FromSeconds(Duration).ToString(@"m\:ss");
    public string VolumeText => $"{Volume:P0}";
    public string PlayPauseIcon => IsPlaying ? "Ⅱ" : "▶";
    public string ShuffleIcon => IsShuffleEnabled ? "Shuffle: On" : "Shuffle: Off";
    public string RepeatIcon => $"Repeat: {RepeatMode}";

    partial void OnPositionChanged(double value) => OnPropertyChanged(nameof(PositionText));
    partial void OnDurationChanged(double value) => OnPropertyChanged(nameof(DurationText));
    partial void OnVolumeChanged(double value)
    {
        if (_player is not null)
            _player.Volume = value;

        OnPropertyChanged(nameof(VolumeText));
    }
    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayPauseIcon));
    partial void OnIsShuffleEnabledChanged(bool value) => OnPropertyChanged(nameof(ShuffleIcon));
    partial void OnRepeatModeChanged(string value) => OnPropertyChanged(nameof(RepeatIcon));

    public PlaybackService(IAudioManager audioManager, LibraryRepository repository)
    {
        _audioManager = audioManager;
        _repository = repository;
    }

    public async Task PlayTrackAsync(Track track, List<Track> queue)
    {
        Queue = queue.ToList();
        CurrentIndex = Queue.FindIndex(t => t.Id == track.Id);
        if (CurrentIndex < 0)
        {
            Queue.Insert(0, track);
            CurrentIndex = 0;
        }

        _originalQueue = Queue.ToList();
        if (IsShuffleEnabled)
            ShuffleUpcomingTracks();
        RefreshQueueItems();
        await LoadAndPlayAsync(track);
    }

    private async Task LoadAndPlayAsync(Track track)
    {
        try
        {
            StopInternal();

            CurrentTrack = track;
            var stream = File.OpenRead(track.SourceUri);
            _player = _audioManager.CreatePlayer(stream);
            _player.Volume = Volume;
            _player.PlaybackEnded += Player_PlaybackEnded;

            _player.Play();
            IsPlaying = true;

            // If the DB has 0, fall back to the player's duration.
            Duration = track.DurationSeconds > 0 ? track.DurationSeconds : _player.Duration;

            StartPositionTimer();
            await _repository.RecordPlayAsync(track);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Playback failed: {ex.Message}");
            CurrentTrack = null;
            IsPlaying = false;
        }
    }

    private void Player_PlaybackEnded(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (RepeatMode == "One")
            {
                await LoadAndPlayAsync(Queue[CurrentIndex]);
                return;
            }

            if (CurrentIndex >= Queue.Count - 1 && RepeatMode == "Off")
            {
                StopInternal();
                return;
            }

            await NextAsync();
        });
    }

    public void Pause()
    {
        if (_player != null && _player.IsPlaying)
        {
            _player.Pause();
            IsPlaying = false;
        }
    }

    public void Play()
    {
        if (_player != null && !_player.IsPlaying)
        {
            _player.Play();
            IsPlaying = true;
        }
    }

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (CurrentTrack is null)
            return;

        if (IsPlaying) Pause();
        else Play();
    }

    [RelayCommand]
    private async Task Previous() => await PreviousAsync();

    [RelayCommand]
    private async Task Next() => await NextAsync();

    [RelayCommand]
    private void ToggleShuffle()
    {
        IsShuffleEnabled = !IsShuffleEnabled;
        var currentTrackId = CurrentTrack?.Id;
        Queue = _originalQueue.ToList();
        CurrentIndex = currentTrackId is int id
            ? Queue.FindIndex(track => track.Id == id)
            : -1;
        if (CurrentIndex < 0 && Queue.Count > 0)
            CurrentIndex = 0;
        if (IsShuffleEnabled)
            ShuffleUpcomingTracks();
        RefreshQueueItems();
    }

    [RelayCommand]
    private void ToggleRepeat()
    {
        RepeatMode = RepeatMode switch
        {
            "Off" => "All",
            "All" => "One",
            _ => "Off",
        };
    }

    public void Seek(double seconds)
    {
        if (_player != null && _player.CanSeek)
        {
            _player.Seek(seconds);
            Position = seconds;
        }
    }

    public async Task NextAsync()
    {
        if (Queue.Count == 0) return;
        if (CurrentIndex >= Queue.Count - 1)
        {
            if (RepeatMode != "All") return;
            CurrentIndex = 0;
        }
        else
        {
            CurrentIndex++;
        }

        await LoadAndPlayAsync(Queue[CurrentIndex]);
    }

    public async Task PreviousAsync()
    {
        if (Queue.Count == 0) return;
        if (CurrentIndex <= 0)
        {
            if (RepeatMode != "All") return;
            CurrentIndex = Queue.Count - 1;
        }
        else
        {
            CurrentIndex--;
        }

        await LoadAndPlayAsync(Queue[CurrentIndex]);
    }

    private void ShuffleUpcomingTracks()
    {
        var upcomingStart = CurrentIndex + 1;
        if (Queue.Count - upcomingStart < 2)
            return;

        var originalUpcoming = Queue.Skip(upcomingStart).Select(track => track.Id).ToArray();
        var random = Random.Shared;
        for (var index = Queue.Count - 1; index > CurrentIndex; index--)
        {
            var swapIndex = random.Next(upcomingStart, index + 1);
            (Queue[index], Queue[swapIndex]) = (Queue[swapIndex], Queue[index]);
        }

        if (Queue.Skip(upcomingStart).Select(track => track.Id).SequenceEqual(originalUpcoming))
            (Queue[upcomingStart], Queue[upcomingStart + 1]) =
                (Queue[upcomingStart + 1], Queue[upcomingStart]);
    }

    private void RefreshQueueItems()
    {
        QueueItems = new ObservableCollection<Track>(Queue);
        OnPropertyChanged(nameof(QueueItems));
        OnPropertyChanged(nameof(Queue));
    }

    private void StopInternal()
    {
        if (_player != null)
        {
            _player.PlaybackEnded -= Player_PlaybackEnded;
            _player.Stop();
            _player.Dispose();
            _player = null;
        }
        IsPlaying = false;
        Position = 0;
        Duration = 0;
        _positionTimer?.Stop();
    }

    private void StartPositionTimer()
    {
        _positionTimer?.Stop();
        _positionTimer = new System.Timers.Timer(250); // Update 4 times a second
        _positionTimer.Elapsed += (s, e) =>
        {
            if (_player != null && _player.IsPlaying)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    // If the user is currently dragging the slider, don't overwrite their position!
                    if (!IsDragging)
                    {
                        Position = _player.CurrentPosition;
                    }
                });
            }
        };
        _positionTimer.Start();
    }
}