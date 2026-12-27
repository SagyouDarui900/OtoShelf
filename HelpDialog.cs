namespace OtoShelf;

/// <summary>使い方と操作ショートカットを表示するダイアログ。</summary>
internal sealed class HelpDialog : Form
{
    public HelpDialog()
    {
        Text = "OtoShelf の使い方";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 560);
        MinimumSize = new Size(480, 360);
        Font = UiTheme.CreateFont();
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        UiControlHelpers.ApplyAppIcon(this);

        var text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Text = HelpText,
            Font = UiTheme.CreateFont(0.5f),
            BackColor = UiTheme.InputBackground,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        var closeButton = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.OK, Dock = DockStyle.Right };
        UiControlHelpers.StyleButton(closeButton, primary: true);
        var buttonPanel = new Panel { Dock = DockStyle.Bottom, Height = UiTheme.ScaleDimension(44, UiTheme.BaseFontSize), Padding = new Padding(8) };
        buttonPanel.Controls.Add(closeButton);

        Controls.Add(text);
        Controls.Add(buttonPanel);
        AcceptButton = closeButton;
        text.SelectionStart = 0;
        textFont = text.Font;
    }

    private readonly Font textFont;

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        var controlTextFont = disposing ? textFont : null;
        base.Dispose(disposing);
        controlTextFont?.Dispose();
        formFont?.Dispose();
    }

    private const string HelpText =
        "■ 基本の流れ\n" +
        "1. 「ファイル → 新しいキャラクター」でプロジェクトを作るか、「プロジェクトを開く (Ctrl+G)」で開きます。\n" +
        "2. 素材フォルダーを登録し、フォルダーまたは検索で素材を探します。「音源を追加 (Ctrl+F)」やドラッグ&ドロップでも音源を追加できます。\n" +
        "3. 素材一覧で波形、長さ、音声形式を見ながら試聴し、使う素材を選びます。\n" +
        "4. Audio Cutで波形をドラッグして範囲を選び、Shift（入力欄外）またはCtrl+Enterで音素として登録します。発音、種別、前後の音、音程、メモなどを編集します。\n" +
        "5. 歌詞をひらがなで入力し、音素の登録順を確認しながら切り出しを続けます。英語の歌詞はそのまま入力でき、カタカナ読みへ変換されます。Lyric Tableで音素を検索し、候補割当で歌詞へ音素を割り当てます。\n" +
        "6. 左側の .wav アイコンをDAWへドラッグ&ドロップすると、切り出しWAVが渡ります（使用回数が自動で増えます）。\n" +
        "7. 「プロジェクトを保存 (Ctrl+S)」で保存します。音声ファイルの移動や欠落がある場合は、Audio Listで場所を再指定します。\n\n" +
        "■ Audio Cut\n" +
        "・ドラッグ: 範囲選択（端ドラッグで微調整、クリックで解除）\n" +
        "・右クリック / Space: 選択範囲の再生・停止\n" +
        "・Shift（入力欄外）/ Ctrl+Enter: 選択範囲を音素登録\n" +
        "・音素バークリック: 選択 / ダブルクリック・右クリック: 試聴\n" +
        "・音素バー端ドラッグ: 開始・終了境界を再編集\n" +
        "・Ctrl+ホイール / Ctrl+＋・Ctrl+− / 画面上部の「−」「＋」: 横ズーム（1段幅0.5〜30秒、1.25倍刻み。マウス位置や選択範囲中心の画面位置を保ちます）\n" +
        "・Ctrl+0: 1段幅を5秒へ戻す\n" +
        "・Shift+ホイール / 画面上部の振幅「−」「＋」: 振幅ズーム（0.5〜8倍、1.25倍刻み。ピッチプレビューにも適用されます）\n" +
        "・歌詞クイック変換: 「+ 息 / → わ / → お / → を / Del」ボタンで現在のモーラを変換\n" +
        "・切り出しWAV: 両端フェード（既定2ms）と境界のゼロクロス吸着で、継ぎ接ぎ時のクリック音を減らします。フェード長、吸着、出力形式（16bit PCM / 24bit PCM / 32bit float）は設定画面で変更できます\n" +
        "・Escape: 再生停止\n\n" +
        "■ Lyric Table\n" +
        "・検索: ファイル名・母音・子音・前の母音・次の子音・音声学属性・フリー検索の2段検索。|| 区切りでOR検索、ローマ字/ひらがなの横断検索に対応\n" +
        "・列ヘッダークリック: 昇順・降順ソート\n" +
        "・セル直接編集: ★ お気に入り、使用回数、メモを表上で編集できます\n" +
        "・行選択: 対応する音素を表示します。行選択での試聴は既定で有効です（「行選択で試聴」で切り替え）\n" +
        "・試聴: 行のダブルクリック、または表にフォーカスがある状態でSpace / Enterを押すと、設定にかかわらず選択中の音素を試聴します。セル編集中は発動しません\n" +
        "・候補割当: 歌詞の現在モーラと前後の音から音素候補を推薦します\n" +
        "・目標ピッチ: 現在モーラを歌わせたい音程をMIDIノート番号（36〜84）で設定すると、目標に近い音程の音素が候補の上位に置かれます。原曲のピッチカーブ（Audio Listの波形プレビューに表示されるF0）や耳コピMIDIの音程と見比べながら、モーラごとに「ピッチ設定」で設定します。候補の理由には「ピッチ差+32セント」のように目標との差が表示されます。音程が離れた素材はDAW側のピッチ変更で劣化しやすいため、目標に近い素材を先に選ぶための目安です。設定しないモーラは発音と文脈だけで順位が決まります。歌詞を変更してモーラ数が変わると位置の対応がずれる場合があるため、歌詞を確定してから設定してください\n" +
        "・英語の読み: 歌詞中の英単語のカタカナ読みを一覧表示し、単語ごとに上書きできます。空欄に戻すと内蔵辞書と規則変換の読みに戻ります。英語の1音節は複数のモーラになる場合があるため、音符1つへ割り当てる場合はDAW側で音素の長さを詰めてください\n" +
        "・Escape: 再生停止\n\n" +
        "■ Audio List\n" +
        "・Space: 選択素材を再生 / 停止（自動再生・ループ・連続再生に対応）\n" +
        "・Enter: フォルダーから一覧へ移動 / 一覧から音素またはAudio Cutを開く\n" +
        "・Esc: 再生停止 / フォルダーツリーへ戻る\n" +
        "・検索: スペース（AND）/ ||（OR）/ -語句（除外）で音源と音素を横断検索\n" +
        "・波形プレビュー: クリック・ドラッグでシーク。振幅波形にF0ピッチカーブを重ねて表示\n" +
        "・行をDAWへドラッグ: 元の音声ファイルを渡します\n" +
        "・複数選択後の「複数素材を編集」: タグ・メモの一括置き換え\n" +
        "・欠落した音源は一覧に残り、「音源を再リンク」で音素データを保ったまま差し替えできます\n" +
        "・音源の削除: 一覧で音源を選択し、「音源を一覧から削除」ボタン、右クリックメニュー、Deleteキーで削除できます（複数選択可）。音声ファイル自体は削除されず、音素と歌詞割当は欠落として保持されます。同じ音源を再び追加すると関連が戻ります。この操作は元に戻す（Undo）では戻せません\n" +
        "・フォルダー登録の解除: ツリーで登録フォルダーを選び、「フォルダー登録を解除」ボタンまたは右クリックメニューで解除できます。監視と再スキャンの対象から外れますが、登録済みの音源は一覧に残ります\n\n" +
        "■ ファイル / 編集\n" +
        "・Ctrl+F: 音源を追加\n" +
        "・Ctrl+G: プロジェクト / 音素DB形式JSONを開く\n" +
        "・Ctrl+S: プロジェクト保存\n" +
        "・Ctrl+Z / Ctrl+Y: 元に戻す / やり直し（テキスト入力中を除く）\n" +
        "・Escape: 再生停止\n\n" +
        "■ 困ったとき\n" +
        "・FLACが読み込めない場合は、Windows Media FoundationのFLACデコード対応が必要です（Windows N版ではMedia Feature Packが必要です）。\n" +
        "・設定は %LOCALAPPDATA%\\OtoShelf\\settings.json、切り出しWAVの既定出力先は %LOCALAPPDATA%\\OtoShelf\\waves です（設定で変更できます）。\n" +
        "・文字が小さい場合は、設定画面の「表示」グループでUIフォントサイズ（9〜14）を変更してください。\n" +
        "・エラーが繰り返し発生する場合は、%LOCALAPPDATA%\\OtoShelf\\logs のログを添えて「ヘルプ → 問題を報告」からGitHub Issuesへ報告してください。";
}
