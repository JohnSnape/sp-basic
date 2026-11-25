// Event trapping: ON TIMER(n) GOSUB, ON KEY(n) GOSUB, TIMER/KEY(n) ON/OFF/STOP.
// QB checks for events between statements. Generated code calls Qb.EventDue() at statement
// boundaries (only in programs that use ON TIMER / ON KEY) and, when it returns a handler
// number, GOSUBs to that handler's label.
using System;
using System.Collections.Generic;

namespace SpBasic.Runtime
{
    public static partial class Qb
    {
        // ---------- TIMER ----------
        static double timerInterval;              // seconds; 0 = no ON TIMER
        static int timerHandler;                  // handler number for the generated dispatch
        static int timerState;                    // 0 off, 1 on, 2 stopped (remembers a pending event)
        static long timerNextMs;
        static bool timerPending;

        public static void OnTimer(double seconds, int handler)
        {
            if (seconds < 1 || seconds > 86400) throw new QbError(5);
            timerInterval = seconds;
            timerHandler = handler;
            timerNextMs = Environment.TickCount64 + (long)(seconds * 1000);
            AnyEvents = true;
        }

        /// <summary>TIMER ON (1) / OFF (0) / STOP (2)</summary>
        public static void TimerState(int state)
        {
            if (state == 1 && timerState != 1) timerNextMs = Environment.TickCount64 + (long)(timerInterval * 1000);
            timerState = state;
            if (state == 0) timerPending = false;
        }

        // ---------- KEY ----------
        // keys 1-10 = F1-F10, 11 = up, 12 = left, 13 = right, 14 = down, 15-25 user-defined, 30/31 = F11/F12
        static readonly int[] keyHandler = new int[32];
        static readonly int[] keyState = new int[32];
        static readonly bool[] keyPending = new bool[32];
        static readonly string[] keyDefined = new string[32];

        public static void OnKey(double n, int handler)
        {
            int k = CLng(n);
            if (k < 1 || k > 31) throw new QbError(5);
            keyHandler[k] = handler;
            AnyEvents = true;
        }

        /// <summary>KEY(n) ON / OFF / STOP; KEY(0) means all keys.</summary>
        public static void KeyState(double n, int state)
        {
            int k = CLng(n);
            if (k < 0 || k > 31) throw new QbError(5);
            for (int i = k == 0 ? 1 : k; i <= (k == 0 ? 31 : k); i++)
            {
                keyState[i] = state;
                if (state == 0) keyPending[i] = false;
            }
        }

        /// <summary>KEY n, CHR$(shift) + CHR$(scancode): define user key 15-25.</summary>
        public static void KeyDefine(double n, string def)
        {
            int k = CLng(n);
            if (k >= 1 && k <= 10) return;            // soft-key text for F1-F10: no key bar here
            if (k < 15 || k > 25 || def.Length != 2) throw new QbError(5);
            keyDefined[k] = def;
        }

        static void OnKeyEvent(string key)
        {
            if (!AnyEvents) return;
            int k = 0;
            if (key.Length == 2 && key[0] == '\0')
            {
                int sc = key[1];
                if (sc >= 59 && sc <= 68) k = sc - 58;      // F1-F10
                else if (sc == 72) k = 11; else if (sc == 75) k = 12; else if (sc == 77) k = 13; else if (sc == 80) k = 14;
                else if (sc == 133) k = 30; else if (sc == 134) k = 31;
                if (k == 0)
                    for (int i = 15; i <= 25; i++)
                        if (keyDefined[i] != null && keyDefined[i][1] == sc) { k = i; break; }
            }
            if (k > 0 && keyHandler[k] != 0 && keyState[k] != 0) keyPending[k] = true;
        }

        /// <summary>Set once a program has ON TIMER or ON KEY: generated code checks events only then.</summary>
        public static bool AnyEvents;

        static bool inEvent;

        /// <summary>Between statements: the handler number of an event due now (and enabled), or 0.
        /// While a handler runs, that event is stopped until its RETURN (EventDone), as in QB.</summary>
        public static int EventDue()
        {
            if (inEvent) return 0;
            if (timerInterval > 0 && timerState != 0 && Environment.TickCount64 >= timerNextMs)
            {
                timerNextMs = Environment.TickCount64 + (long)(timerInterval * 1000);
                timerPending = true;
            }
            if (timerPending && timerState == 1)
            {
                timerPending = false;
                inEvent = true;
                return timerHandler;
            }
            for (int k = 1; k < 32; k++)
                if (keyPending[k] && keyState[k] == 1)
                {
                    keyPending[k] = false;
                    inEvent = true;
                    return keyHandler[k];
                }
            return 0;
        }

        /// <summary>The event handler's RETURN.</summary>
        public static void EventDone() => inEvent = false;

        // ---------- odds and ends shared with the screen ----------

        public static void Beep() { Screen.Flush(); BeepNow(); }

        static void BeepNow() => BeepSound();
    }

    public static class QbArrayExtensions
    {
        /// <summary>The elements from the given subscripts to the end, as numbers (PALETTE USING).</summary>
        public static long[] ValuesFrom<T>(this QbArray<T> a, int[] index) where T : unmanaged
        {
            var data = a.Elements;
            int start = 0;
            if (index != null)
            {
                int dims = index.Length;
                for (int d = dims - 1; d >= 0; d--)   // first subscript varies fastest, as in QB
                {
                    int lo = a.LBound(d + 1), len = a.UBound(d + 1) - lo + 1;
                    int k = index[d] - lo;
                    if (k < 0 || k >= len) throw new QbError(9);
                    start = start * len + k;
                }
            }
            var o = new long[data.Length - start];
            for (int i = 0; i < o.Length; i++) o[i] = Convert.ToInt64((object)data[start + i]);
            return o;
        }
    }
}
