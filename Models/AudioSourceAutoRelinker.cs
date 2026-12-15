using OtoShelf.Audio;

namespace OtoShelf.Models;

/// <summary>自動再リンク判定の結果区分。</summary>
public enum AutoRelinkOutcome
{
    /// <summary>候補がちょうど1件で、自動で再リンクした。</summary>
    Relinked,

    /// <summary>候補が0件のため、欠落表示のままにした。</summary>
    NoCandidate,

    /// <summary>候補が複数あるため、自動では決めず欠落表示のままにした。</summary>
    MultipleCandidates,

    /// <summary>
    /// 候補は1件だが、同じ候補が別の欠落音源の候補にもなっているため、
    /// 自動では決めず欠落表示のままにした。
    /// </summary>
    AmbiguousCandidate,

    /// <summary>再リンク処理で例外が発生したため、欠落表示のままにした。</summary>
    Failed
}

/// <summary>欠落音源1件分の自動再リンク結果。</summary>
public sealed record AutoRelinkEntry(
    AudioSourceInfo Source,
    AutoRelinkOutcome Outcome,
    int CandidateCount,
    string? OldPath,
    string? NewPath,
    string? ErrorMessage);

/// <summary>
/// 自動再リンク全体の結果。<see cref="HasChanges"/> が true の場合、
/// 呼び出し側はプロジェクトの変更フラグを立てること。
/// <see cref="PathRemap"/> は旧パス（完全パス）から新パス（完全パス）への対応で、
/// 現在開いている音源パスなどの差し替えに使う。
/// <see cref="CandidateCounts"/> は再リンクされなかった欠落音源について、
/// 旧パス（完全パス）から候補数への対応で、欠落表示への候補数表示に使う。
/// </summary>
public sealed record AutoRelinkResult(
    IReadOnlyList<AutoRelinkEntry> Entries,
    IReadOnlyDictionary<string, string> PathRemap,
    IReadOnlyDictionary<string, int> CandidateCounts,
    IReadOnlyList<string> Warnings)
{
    public int RelinkedCount => Entries.Count(entry => entry.Outcome == AutoRelinkOutcome.Relinked);

    public bool HasChanges => RelinkedCount > 0;
}

/// <summary>
/// 欠落した音源について、登録フォルダー内の候補（ファイル名・長さ・
/// サンプルレート・チャンネル数で一致）がちょうど1件のときだけ自動で
/// 再リンクするサービス。候補判定は手動再リンクと同じ
/// <see cref="AudioSourceRelinker.FindCandidates"/> を再利用し、
/// 再リンク自体も <see cref="AudioSourceRelinker.Relink"/> を使うため、
/// 音素・歌詞との関連付けは手動再リンクと同じく維持される。
/// 複数候補のときは自動で決めず、候補数を結果として返す。
///
/// 呼び出し側の配線（コーディネーター統合）:
/// プロジェクト読込時と再スキャン時に呼ぶ。再スキャン時は、スキャンで
/// 見つかった音源をプロジェクトへ新規登録する前に呼ぶこと。登録後に呼ぶと、
/// 移動先ファイルが別音源として登録済みになり候補から除外される。
/// </summary>
public static class AudioSourceAutoRelinker
{
    /// <summary>音源ファイルが欠落しているか（パスが空、またはファイルが存在しない）。</summary>
    public static bool IsMissing(AudioSourceInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return string.IsNullOrWhiteSpace(source.ResolvedPath) || !File.Exists(source.ResolvedPath);
    }

    /// <summary>
    /// 利用可能な音源一覧から、欠落音源の再リンク候補を探す。
    /// 手動再リンクダイアログと同じ判定（<see cref="AudioSourceRelinker.FindCandidates"/>）である。
    /// </summary>
    public static IReadOnlyList<AudioSourceInfo> FindCandidates(
        OnsoProject project,
        AudioSourceInfo missingSource,
        IEnumerable<AudioSourceInfo> availableSources) =>
        AudioSourceRelinker.FindCandidates(project, missingSource, availableSources);

    /// <summary>
    /// 欠落音源ごとの候補数を返す。キーは欠落音源の旧パス（完全パス）である。
    /// プロジェクトを変更しない。
    /// </summary>
    public static IReadOnlyDictionary<string, int> CountCandidatesForMissing(
        OnsoProject project,
        IEnumerable<AudioSourceInfo> availableSources)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(availableSources);

        var available = availableSources as IReadOnlyList<AudioSourceInfo> ?? availableSources.ToArray();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in project.AudioSources.Where(IsMissing))
        {
            var key = NormalizePathKey(source);
            if (key.Length == 0)
                continue;
            counts[key] = FindCandidates(project, source, available).Count;
        }

        return counts;
    }

    /// <summary>
    /// 登録フォルダーをスキャンし、その結果で自動再リンクを試みる。
    /// スキャンできないフォルダーは警告として結果へ含める。
    /// </summary>
    /// <summary>
    /// 登録フォルダーをスキャンし、利用可能な音源一覧と警告を返す。
    /// プロジェクト自体は変更しないため、背景スレッドで実行できる。
    /// 再リンクの適用（<see cref="TryAutoRelink"/>）はUIスレッドで行うこと。
    /// </summary>
    public static (IReadOnlyList<AudioSourceInfo> Sources, IReadOnlyList<string> Warnings) ScanAvailableSources(
        OnsoProject project,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var available = new List<AudioSourceInfo>();
        var warnings = new List<string>();
        foreach (var folder in project.AudioFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                warnings.Add($"素材フォルダーが見つかりません: {folder}");
                continue;
            }

            try
            {
                var scanResult = AudioLibraryScanner.Scan(folder, cancellationToken);
                available.AddRange(scanResult.Sources);
                warnings.AddRange(scanResult.Warnings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                warnings.Add($"素材フォルダーを検索できません: {folder}（{ErrorReporting.Describe(ex)}）");
            }
        }

        return (available, warnings);
    }

    public static AutoRelinkResult ScanAndTryAutoRelink(
        OnsoProject project,
        CancellationToken cancellationToken = default)
    {
        var (available, warnings) = ScanAvailableSources(project, cancellationToken);
        return TryAutoRelink(project, available, warnings);
    }

    /// <summary>
    /// 利用可能な音源一覧に対して自動再リンクを試みる。
    /// 候補がちょうど1件で、かつその候補が他の欠落音源の候補になっていない
    /// 場合だけ再リンクする。再リンクした音源のメタデータ（長さ・
    /// サンプルレート・ビット深度・チャンネル数・対応可否・状態）は
    /// 候補側の値へ更新する。
    /// </summary>
    public static AutoRelinkResult TryAutoRelink(
        OnsoProject project,
        IEnumerable<AudioSourceInfo> availableSources,
        IReadOnlyList<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(availableSources);

        var available = availableSources as IReadOnlyList<AudioSourceInfo> ?? availableSources.ToArray();
        var missingSources = project.AudioSources.Where(IsMissing).ToArray();

        // 先に全欠落音源の候補を求める。同じ候補が複数の欠落音源に現れる場合は
        // どちらへ割り当てるか自動で決められないため、競合として扱う。
        var candidatesBySource = new Dictionary<AudioSourceInfo, IReadOnlyList<AudioSourceInfo>>();
        var candidateUseCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in missingSources)
        {
            var candidates = FindCandidates(project, source, available);
            candidatesBySource[source] = candidates;
            foreach (var candidate in candidates)
            {
                var key = Path.GetFullPath(candidate.ResolvedPath);
                candidateUseCounts[key] = candidateUseCounts.GetValueOrDefault(key) + 1;
            }
        }

        var entries = new List<AutoRelinkEntry>(missingSources.Length);
        var pathRemap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var candidateCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in missingSources)
        {
            var candidates = candidatesBySource[source];
            var oldPath = NormalizePathKey(source);
            var oldPathOrNull = oldPath.Length == 0 ? null : oldPath;

            if (candidates.Count == 0)
            {
                entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.NoCandidate, 0, oldPathOrNull, null, null));
                if (oldPathOrNull is not null)
                    candidateCounts[oldPathOrNull] = 0;
                continue;
            }

            if (candidates.Count > 1)
            {
                entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.MultipleCandidates, candidates.Count, oldPathOrNull, null, null));
                if (oldPathOrNull is not null)
                    candidateCounts[oldPathOrNull] = candidates.Count;
                continue;
            }

            var candidate = candidates[0];
            var candidatePath = Path.GetFullPath(candidate.ResolvedPath);
            if (candidateUseCounts.GetValueOrDefault(candidatePath) > 1)
            {
                entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.AmbiguousCandidate, candidates.Count, oldPathOrNull, null, null));
                if (oldPathOrNull is not null)
                    candidateCounts[oldPathOrNull] = candidates.Count;
                continue;
            }

            try
            {
                if (!AudioSourceRelinker.Relink(project, source, candidatePath))
                {
                    // 候補が現在のパスと同じ場合。欠落判定と矛盾するため候補なしとして扱う。
                    entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.NoCandidate, 0, oldPathOrNull, null, null));
                    if (oldPathOrNull is not null)
                        candidateCounts[oldPathOrNull] = 0;
                    continue;
                }

                source.DurationSeconds = candidate.DurationSeconds;
                source.SampleRate = candidate.SampleRate;
                source.BitsPerSample = candidate.BitsPerSample;
                source.Channels = candidate.Channels;
                source.IsSupported = candidate.IsSupported;
                source.StatusMessage = candidate.StatusMessage ?? "利用可能";

                entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.Relinked, candidates.Count, oldPathOrNull, source.ResolvedPath, null));
                if (oldPathOrNull is not null)
                    pathRemap[oldPathOrNull] = source.ResolvedPath;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException)
            {
                entries.Add(new AutoRelinkEntry(source, AutoRelinkOutcome.Failed, candidates.Count, oldPathOrNull, null, ErrorReporting.Describe(ex)));
                if (oldPathOrNull is not null)
                    candidateCounts[oldPathOrNull] = candidates.Count;
            }
        }

        return new AutoRelinkResult(entries, pathRemap, candidateCounts, warnings ?? []);
    }

    private static string NormalizePathKey(AudioSourceInfo source)
    {
        var path = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
