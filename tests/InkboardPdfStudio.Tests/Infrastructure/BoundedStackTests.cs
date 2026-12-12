using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Tests.Infrastructure;

/// <summary>
/// 有界栈（撤销快照上限）行为锁死：超限丢最旧、LIFO 顺序、边界容量。
/// </summary>
public static class BoundedStackTests
{
    public static void Run()
    {
        PushPop_ShouldBeLifo();
        Overflow_ShouldDropOldest();
        Clear_ShouldEmptyStack();
        InvalidCapacity_ShouldThrow();
        Trim_ShouldKeepMostRecent();
    }

    private static void Trim_ShouldKeepMostRecent()
    {
        var stack = new BoundedStack<int>(30);
        for (var i = 1; i <= 20; i++)
        {
            stack.Push(i);
        }

        stack.Trim(5);
        TestAssert.Equal(5, stack.Count, "Trim 后只保留最近 5 个。");
        TestAssert.Equal(20, stack.Pop(), "保留的是最新的元素。");
        TestAssert.Equal(19, stack.Pop(), "相对顺序不变（次新在次顶）。");

        stack.Trim(10);
        TestAssert.Equal(3, stack.Count, "Trim 到大于当前数量时不扩容。");
    }

    private static void PushPop_ShouldBeLifo()
    {
        var stack = new BoundedStack<int>(10);
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);

        TestAssert.Equal(3, stack.Count, "栈应含三个元素。");
        TestAssert.Equal(3, stack.Pop(), "LIFO：后进先出。");
        TestAssert.Equal(2, stack.Pop(), "LIFO：顺序保持。");
        TestAssert.Equal(1, stack.Pop(), "LIFO：先进后出。");
        TestAssert.Equal(0, stack.Count, "弹空后计数为 0。");
    }

    private static void Overflow_ShouldDropOldest()
    {
        var stack = new BoundedStack<string>(60);
        for (var i = 1; i <= 65; i++)
        {
            stack.Push($"item-{i}");
        }

        TestAssert.Equal(60, stack.Count, "超限后只保留容量内的元素（60 个撤销步）。");

        // 最旧的 item-1..5 被丢弃，顶部是最新 item-65
        TestAssert.Equal("item-65", stack.Pop(), "顶部应为最新元素。");
        var popped = 1;
        while (stack.Count > 0)
        {
            stack.Pop();
            popped++;
        }

        TestAssert.Equal(60, popped, "丢弃 5 个最旧后剩余 60 个可弹出。");
    }

    private static void Clear_ShouldEmptyStack()
    {
        var stack = new BoundedStack<int>(5);
        stack.Push(1);
        stack.Push(2);
        stack.Clear();
        TestAssert.Equal(0, stack.Count, "Clear 应清空全部元素。");
    }

    private static void InvalidCapacity_ShouldThrow()
    {
        var threw = false;
        try
        {
            _ = new BoundedStack<int>(0);
        }
        catch (ArgumentOutOfRangeException)
        {
            threw = true;
        }

        TestAssert.True(threw, "容量小于 1 应抛 ArgumentOutOfRangeException。");
    }
}
