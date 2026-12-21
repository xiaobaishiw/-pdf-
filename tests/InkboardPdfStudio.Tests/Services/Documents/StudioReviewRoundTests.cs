using System.Windows;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioReviewRoundTests
{
    public static void Run()
    {
        var item = new ReviewItem(1, ReviewKind.Comment, "批注", "重复", new Point(.5, .2));
        var twin = item with { };
        ReviewItem[] rows = [item, twin, item with { PageNumber = 2 }];
        var round = new ReviewRound(rows);
        rows[1] = rows[2];
        TestAssert.True(!round.Repeat() && !round.Back() && round.Remembered == 0 && round.Reviewed == 0);
        TestAssert.True(round.Answer(false) && ReferenceEquals(round.Current, twin));
        TestAssert.True(round.Answer(true) && !round.Repeat() && round.Current!.PageNumber == 2);
        TestAssert.True(round.Back() && ReferenceEquals(round.Current, twin) && round.Again == 0 && round.Remembered == 1);
        TestAssert.True(round.Answer(true) && round.Answer(false) && round.Complete);
        TestAssert.True(!round.Answer(false) && round.Again == 1 && round.Remembered == 2);
        TestAssert.True(round.Back() && round.Remembered == 1 && round.Answer(true));
        TestAssert.True(round.Repeat() && round.Pass == 2 && round.Count == 2 && round.Remembered == 1);
        TestAssert.True(!round.Back() && ReferenceEquals(round.Current, twin));
        TestAssert.True(round.Answer(true) && round.Answer(false) && round.Repeat());
        TestAssert.True(round.Pass == 3 && round.Count == 1 && round.Remembered == 2);
        TestAssert.True(round.Answer(false) && !round.Repeat() && round.Remembered == 3 && round.Current == null);
        var large = Enumerable.Range(1, 20000).Select(i => item with { PageNumber = i }).ToArray();
        round = new ReviewRound(large);
        foreach (var entry in large) TestAssert.True(round.Answer(entry.PageNumber % 4 == 0));
        TestAssert.True(round.Complete && round.Remembered == 15000 && round.Again == 5000 && round.Repeat());
        for (var i = 1; i <= 5000; i++)
            TestAssert.True(round.Current?.PageNumber == i * 4 && round.Answer(false));
        TestAssert.True(round.Remembered == 20000 && !round.Repeat());
        Console.WriteLine("PASS ROUND duplicate notes, retry order, correction, filtered queue and 20000 entries");
    }
}
