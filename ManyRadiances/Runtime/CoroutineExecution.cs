using System;
using System.Collections;

namespace ManyRadiances.Runtime
{
    internal static class CoroutineExecution
    {
        public static void RunSynchronously(IEnumerator routine, string operation)
        {
            if (routine == null) return;
            while (routine.MoveNext())
            {
                if (routine.Current is IEnumerator nested)
                {
                    RunSynchronously(nested, operation);
                    continue;
                }
                throw new InvalidOperationException(
                    $"{operation} yielded '{routine.Current ?? "one frame"}' at a synchronous scene boundary");
            }
        }

        public static void RunWithoutWaiting(IEnumerator routine)
        {
            if (routine == null) return;
            while (routine.MoveNext())
                if (routine.Current is IEnumerator nested)
                    RunWithoutWaiting(nested);
        }
    }
}
