namespace OtoShelf.Tests;

/// <summary>
/// STA スレッドでテスト本体を実行する共有ヘルパー。
/// 15 ファイルに個別定義されていた RunSta を集約したもので、挙動は従来どおり
/// （STA スレッド生成・30 秒 Join・タイムアウト時はスレッドが残る）である。
/// </summary>
internal static class StaTestHelper
{
    internal static void RunSta(Action action, Func<string>? stepProvider = null)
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
        Assert.True(
            thread.Join(TimeSpan.FromSeconds(30)),
            stepProvider is null
                ? "The STA test thread did not finish within 30 seconds."
                : $"The STA test thread did not finish within 30 seconds (step={stepProvider()}).");
        Assert.Null(failure);
    }
}
