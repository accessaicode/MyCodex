using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class DeferredActionTests
    {
        [Test]
        public void Request_RunsOnceForRepeatedRequestsWithinTheDelay()
        {
            var runs = 0;
            using (var action = new DeferredAction(50, () => { runs++; return Task.CompletedTask; }))
            {
                action.Request();
                action.Request();
                action.Request();
                Assert.That(action.IsPending, Is.True);

                PumpUntil(() => runs > 0);
                PumpFor(150);

                Assert.That(runs, Is.EqualTo(1));
                Assert.That(action.IsPending, Is.False);

                action.Request();
                PumpUntil(() => runs > 1);
                Assert.That(runs, Is.EqualTo(2));
            }
        }

        [Test]
        public void RequestsDuringASaveWaitAndRunOnceWithTheLatestState()
        {
            var first = new TaskCompletionSource<bool>();
            var runs = 0;
            using (var action = new DeferredAction(30, () => ++runs == 1 ? first.Task : Task.CompletedTask))
            {
                action.Request();
                PumpUntil(() => runs == 1);
                action.Request();
                action.Request();
                PumpFor(100);
                Assert.That(runs, Is.EqualTo(1));
                first.SetResult(true);
                PumpUntil(() => runs >= 2);
                Assert.That(action.IsPending, Is.False);
                Assert.That(runs, Is.EqualTo(2));
            }
        }

        [Test]
        public void Dispose_DropsAPendingRun()
        {
            var runs = 0;
            var action = new DeferredAction(50, () => { runs++; return Task.CompletedTask; });
            action.Request();
            action.Dispose();

            PumpFor(150);

            Assert.That(runs, Is.EqualTo(0));
        }

        private static void PumpUntil(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.That(watch.ElapsedMilliseconds, Is.LessThan(5000), "The deferred action did not run.");
                System.Windows.Forms.Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        private static void PumpFor(int milliseconds)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < milliseconds)
            {
                System.Windows.Forms.Application.DoEvents();
                Thread.Sleep(5);
            }
        }
    }
}
