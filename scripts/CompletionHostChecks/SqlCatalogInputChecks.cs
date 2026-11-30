using Zea.SqlIntegration;

internal static class SqlCatalogInputChecks
{
    internal static void Run()
    {
        var tracker = new SqlCatalogInputTracker();
        var capture = tracker.Current.Generation;
        for (var index = 0; index < 1000; index++) tracker.Observe(SqlCatalogInputKind.PointerMove);
        Require(tracker.Current.Generation == capture,
            "Moving the pointer during a catalog capture must leave its input revision unchanged.");
        Require(tracker.Current.KindSince(capture) == SqlCatalogInputKind.None,
            "An uninterrupted capture must have no cancellation input kind.");

        foreach (var kind in new[] { SqlCatalogInputKind.PointerButton, SqlCatalogInputKind.PointerWheel,
            SqlCatalogInputKind.KeyDown, SqlCatalogInputKind.KeyUp })
        {
            capture = tracker.Current.Generation;
            tracker.Observe(kind);
            var changed = tracker.Current;
            Require(changed.Generation == capture + 1 && changed.KindSince(capture) == kind,
                $"A {kind} must invalidate the active capture and report its input kind.");
            tracker.Observe(SqlCatalogInputKind.PointerMove);
            tracker.Observe(SqlCatalogInputKind.None);
            Require(tracker.Current.Generation == changed.Generation && tracker.Current.KindSince(capture) == kind,
                "Ignored pointer movement must preserve the input that canceled the capture.");

            var nextCapture = tracker.Current.Generation;
            Require(tracker.Current.KindSince(nextCapture) == SqlCatalogInputKind.None,
                "A later capture with no new input must not report an earlier cancellation kind.");
        }

        ConcurrentSnapshots();
        ConcurrentWriters();
    }

    private static void ConcurrentSnapshots()
    {
        var tracker = new SqlCatalogInputTracker();
        using var start = new ManualResetEventSlim();
        var writer = Task.Run(() =>
        {
            start.Wait();
            for (var index = 0; index < 50000; index++)
            {
                tracker.Observe(SqlCatalogInputKind.KeyDown);
                tracker.Observe(SqlCatalogInputKind.PointerButton);
            }
        });
        start.Set();
        do
        {
            var current = tracker.Current;
            var expected = current.Generation == 0 ? SqlCatalogInputKind.None :
                current.Generation % 2 == 1 ? SqlCatalogInputKind.KeyDown : SqlCatalogInputKind.PointerButton;
            Require(current.Kind == expected,
                "A concurrent snapshot must pair the revision with the input that caused that exact revision.");
        }
        while (!writer.IsCompleted);
        writer.GetAwaiter().GetResult();
    }

    private static void ConcurrentWriters()
    {
        const int observationsPerWriter = 10000;
        var tracker = new SqlCatalogInputTracker();
        var capture = tracker.Current.Generation;
        var writersRemaining = 2;
        using var start = new ManualResetEventSlim();
        var reader = Task.Run(() =>
        {
            start.Wait();
            var previous = tracker.Current;
            while (Volatile.Read(ref writersRemaining) != 0)
            {
                var current = tracker.Current;
                Require(current.Generation >= previous.Generation,
                    "Concurrent catalog input snapshots must never move backwards.");
                if (current.Generation == previous.Generation)
                    Require(current.Kind == previous.Kind,
                        "One input revision must never be paired with two different cancellation kinds.");
                if (current.Generation > capture)
                    Require(current.Kind is SqlCatalogInputKind.KeyDown or SqlCatalogInputKind.PointerButton,
                        "A changed concurrent snapshot must retain an observed cancellation kind.");
                previous = current;
            }
        });
        var writers = new[] { SqlCatalogInputKind.KeyDown, SqlCatalogInputKind.PointerButton }.Select(kind => Task.Run(() =>
        {
            start.Wait();
            try
            {
                for (var index = 0; index < observationsPerWriter; index++)
                {
                    tracker.Observe(kind);
                    tracker.Observe(SqlCatalogInputKind.PointerMove);
                }
            }
            finally { Interlocked.Decrement(ref writersRemaining); }
        })).ToArray();
        start.Set();
        Task.WaitAll([.. writers, reader]);
        var final = tracker.Current;
        Require(final.Generation == observationsPerWriter * writers.Length,
            "Concurrent input observations must each invalidate the revision once without losing events.");
        Require(final.KindSince(final.Generation) == SqlCatalogInputKind.None,
            "A capture started after concurrent input must begin without a stale cancellation reason.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
