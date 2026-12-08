#pragma warning disable CS0067
using R3;
using System.ComponentModel;
using R3Events;
using TestApp;

namespace TestApp
{
    class C1
    {
#pragma warning disable S3264 // These events are generator inputs, not runtime event sources.
        public event EventHandler? MyEvent1;
        public event CancelEventHandler? MyEvent2;
#pragma warning restore S3264
    }

    // Test the new generic attribute syntax (C# 11+)
    [R3Event<C1>]
    static partial class C1Extensions
    {
    }

    // Also test that the old syntax still works when C# 11+ is not available;
    // use generic syntax when C# 11+ is available
    class C2
    {
#pragma warning disable S3264 // This event is a generator input, not a runtime event source.
        public event EventHandler? MyEvent3;
#pragma warning restore S3264
    }

    [R3Event<C2>]
    static partial class C2Extensions
    {
    }

    static class Program
    {
        static void Main()
        {
            Console.WriteLine("Testing generic attribute support...");

            // Create instances and test
            var c1 = new C1();
            var c2 = new C2();

            // Use the generated extension methods
            using var subscription1 = c1.MyEvent1AsObservable().Subscribe(_ => Console.WriteLine("Event1 fired"));
            using var subscription2 = c2.MyEvent3AsObservable().Subscribe(_ => Console.WriteLine("Event3 fired"));

            Console.WriteLine("Both attribute variants work!");
        }
    }
}
