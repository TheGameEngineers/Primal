// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using System;
using System.Diagnostics;
using System.Windows;

namespace PrimalEditor;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
partial class App : Application
{
    public App()
    {
#if DEBUG
        if (Debugger.IsAttached) return;

        for (int i = Trace.Listeners.Count - 1; i >= 0; --i)
        {
            if (Trace.Listeners[i] is DefaultTraceListener listener)
            {
                Trace.Listeners.Remove(listener);
            }
        }

        Trace.Listeners.Add(new NonBreakingTraceListener());
#endif
    }
}

#if DEBUG
// This class is used to prevent the debugger from breaking on assertions and trace messages.
// It's only used when it's not attached to the debugger, so that the application can continue running without interruption.
sealed class NonBreakingTraceListener : TraceListener
{
    public override void Write(string message)
    {
        Debugger.Log(0, "Trace", message);
    }

    public override void WriteLine(string message)
    {
        Debugger.Log(0, "Trace", message + Environment.NewLine);
    }

    public override void Fail(string message, string detailMessage)
    {
        Debugger.Log(0, "Assertion", $"Assertion failed: {message}{Environment.NewLine}{detailMessage}{Environment.NewLine}");
    }
}
#endif
