using System.Reflection;
using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 音源の削除とフォルダー登録解除（項目4）のテスト。
/// 手計算の根拠: 音源A（主音源）にパス一致の音素2件とパス未設定の音素1件、
/// 音源Bにパス一致の音素1件を置く。Aの関連音素は2+1=3件、Bは1件で、合計4件である。
/// 除去後も音素は4件のまま残り、同じパスの音源を再び追加すると関連が戻る。
/// </summary>
[Collection("UI")]
public sealed class AudioSourceRemovalTests
{
    [Fact]
    public void RemoveAudioSourceKeepsPhonemesAsMissingAndMarksDirty()
    {
        var (session, sourceA, sourceB) = CreateSessionWithSources();

        Assert.Equal(3, session.CountPhonemesForAudioSource(sourceA));
        Assert.Equal(1, session.CountPhonemesForAudioSource(sourceB));
        Assert.False(session.IsDirty);

        var removed = session.RemoveAudioSources([sourceA]);

        Assert.Single(removed);
        Assert.Single(session.Project.AudioSources);
        Assert.Same(sourceB, session.Project.AudioSources[0]);
        // 音素は4件すべて残り、Aの音素は対応する音源がない欠落状態になる。
        Assert.Equal(4, session.Project.Phonemes.Count);
        Assert.DoesNotContain(session.Project.AudioSources, source =>
            AudioPaths.Same(source.ResolvedPath, sourceA.ResolvedPath));
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void RemoveMultipleAudioSourcesKeepsAllPhonemes()
    {
        var (session, sourceA, sourceB) = CreateSessionWithSources();

        var removed = session.RemoveAudioSources([sourceA, sourceB]);

        Assert.Equal(2, removed.Count);
        Assert.Empty(session.Project.AudioSources);
        Assert.Equal(4, session.Project.Phonemes.Count);
        Assert.True(session.IsDirty);

        // 登録されていない音源の除去では何も起きない。
        session.IsDirty = false;
        Assert.Empty(session.RemoveAudioSources([sourceA]));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void ReaddingSamePathSourceRestoresPhonemeAssociation()
    {
        var (session, sourceA, _) = CreateSessionWithSources();
        session.RemoveAudioSources([sourceA]);

        // 再スキャンや再追加で同じパスの音源が戻ると、音素との関連が復旧する。
        var readded = new AudioSourceInfo
        {
            OriginalPath = sourceA.ResolvedPath,
            ResolvedPath = sourceA.ResolvedPath,
            FileName = sourceA.FileName
        };
        session.Project.AudioSources.Add(readded);

        Assert.Equal(3, session.CountPhonemesForAudioSource(readded));
        Assert.Equal(4, session.Project.Phonemes.Count);
    }

    [Fact]
    public void UnregisterAudioFolderKeepsSourcesAndMarksDirty()
    {
        var (session, sourceA, sourceB) = CreateSessionWithSources();
        var folderA = Path.GetDirectoryName(sourceA.ResolvedPath)!;
        var folderB = Path.GetDirectoryName(sourceB.ResolvedPath)!;
        session.Project.AudioFolders.Add(folderA);
        session.Project.AudioFolders.Add(folderB);

        Assert.True(session.IsRegisteredAudioFolder(folderB));
        Assert.True(session.UnregisterAudioFolder(folderB));

        Assert.False(session.IsRegisteredAudioFolder(folderB));
        Assert.True(session.IsRegisteredAudioFolder(folderA));
        // 音源は2件とも残る。
        Assert.Equal(2, session.Project.AudioSources.Count);
        Assert.True(session.IsDirty);

        // 未登録フォルダーの解除は失敗し、変更フラグも立たない。
        session.IsDirty = false;
        Assert.False(session.UnregisterAudioFolder(folderB));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void UnregisteredFolderLeavesWatcherTargets()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-removal-{Guid.NewGuid():N}");
        var folderA = Path.Combine(root, "a");
        var folderB = Path.Combine(root, "b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);
        try
        {
            RunSta(() =>
            {
                var session = new ProjectSession();
                session.Project.AudioFolders.Add(folderA);
                session.Project.AudioFolders.Add(folderB);
                session.Project.AudioSources.Add(new AudioSourceInfo
                {
                    OriginalPath = Path.Combine(folderB, "song.wav"),
                    ResolvedPath = Path.Combine(folderB, "song.wav"),
                    FileName = "song.wav"
                });

                using var watcher = new AudioLibraryWatcherService();
                Assert.Empty(watcher.Configure(session.Project.AudioFolders));
                Assert.Equal(2, watcher.WatchedFolders.Count);
                Assert.Contains(folderA, watcher.WatchedFolders);
                Assert.Contains(folderB, watcher.WatchedFolders);

                Assert.True(session.UnregisterAudioFolder(folderB));
                Assert.Empty(watcher.Configure(session.Project.AudioFolders));

                // 解除後は監視対象から外れ、音源は残る。
                Assert.Single(watcher.WatchedFolders);
                Assert.Equal(folderA, watcher.WatchedFolders[0]);
                Assert.Single(session.Project.AudioSources);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AudioListExposesRemovalControlsAndDeleteKeyWithoutSelection()
    {
        RunSta(() =>
        {
            var session = new ProjectSession();
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1200, 700) };
            using var view = new AudioListView(session);
            host.Controls.Add(view);
            var intendedClientSize = host.ClientSize;
            host.Show();
            host.ClientSize = intendedClientSize;
            host.PerformLayout();

            var buttons = Descendants(view).OfType<Button>().Select(button => button.Text).ToArray();
            Assert.Contains("音源を一覧から削除", buttons);
            Assert.Contains("フォルダー登録を解除", buttons);

            var listView = Descendants(view).OfType<ListView>().Single();
            Assert.NotNull(listView.ContextMenuStrip);
            Assert.Contains(
                listView.ContextMenuStrip!.Items.Cast<ToolStripItem>().Select(item => item.Text),
                text => text == "音源を一覧から削除");

            var treeView = Descendants(view).OfType<TreeView>().Single();
            Assert.NotNull(treeView.ContextMenuStrip);
            Assert.Contains(
                treeView.ContextMenuStrip!.Items.Cast<ToolStripItem>().Select(item => item.Text),
                text => text == "フォルダー登録を解除");

            // 未選択で Delete を押しても確認ダイアログは出ず、選択を促す表示になる。
            string? status = null;
            view.StatusMessage += message => status = message;
            var onKeyDown = typeof(Control).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!;
            onKeyDown.Invoke(listView, [new KeyEventArgs(Keys.Delete)]);
            Assert.Equal("削除する音源を一覧から選択してください。", status);

            // 未登録ノード選択中の解除ボタンもダイアログなしで案内になる。
            status = null;
            Descendants(view).OfType<Button>().Single(button => button.Text == "フォルダー登録を解除").PerformClick();
            Assert.Equal("登録を解除するフォルダーをツリーから選択してください。", status);
        });
    }

    private static (ProjectSession Session, AudioSourceInfo SourceA, AudioSourceInfo SourceB) CreateSessionWithSources()
    {
        var folderA = Path.Combine(Path.GetTempPath(), "otoshelf-removal-a");
        var folderB = Path.Combine(Path.GetTempPath(), "otoshelf-removal-b");
        var pathA = Path.Combine(folderA, "song-a.wav");
        var pathB = Path.Combine(folderB, "song-b.wav");
        var sourceA = new AudioSourceInfo { OriginalPath = pathA, ResolvedPath = pathA, FileName = "song-a.wav" };
        var sourceB = new AudioSourceInfo { OriginalPath = pathB, ResolvedPath = pathB, FileName = "song-b.wav" };

        var session = new ProjectSession();
        session.Project.AudioFilePath = pathA;
        session.Project.AudioSources.Add(sourceA);
        session.Project.AudioSources.Add(sourceB);
        session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "あ", SourceAudioPath = pathA, StartSeconds = 0.1, EndSeconds = 0.5 });
        session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "い", SourceAudioPath = pathA, StartSeconds = 0.6, EndSeconds = 1.0 });
        session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "う", SourceAudioPath = string.Empty, StartSeconds = 1.1, EndSeconds = 1.5 });
        session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "え", SourceAudioPath = pathB, StartSeconds = 0.2, EndSeconds = 0.7 });
        session.IsDirty = false;
        return (session, sourceA, sourceB);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
