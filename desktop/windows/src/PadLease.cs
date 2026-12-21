using System;
using System.Threading;
using System.Windows.Forms;

namespace Wiggle {
    // Single-use, on the creating STA only. No caller-supplied target or HWND.
    internal sealed class PadLease {
        enum Phase { Initializing, Fresh, Applying, Active, Retracting, Closed }
        readonly int thread;
        readonly Pad pad;
        readonly IntPtr original;
        Phase phase;
        string expected;
        bool sawChange;
        bool allowSetText;

        public PadLease() {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("PadLease needs an STA.");
            thread = Thread.CurrentThread.ManagedThreadId;
            pad = new Pad(this);
            original = pad.Handle; // Materialize the private native EDIT before arming.
            phase = Phase.Fresh;
        }

        public TextBox Field { get { return pad; } }

        void VerifyThread() {
            if (Thread.CurrentThread.ManagedThreadId != thread)
                throw new InvalidOperationException("Use the pad on its creating thread.");
        }

        bool Safe(string value) {
            return !pad.IsDisposed && !pad.Disposing && pad.IsHandleCreated &&
                   pad.Handle == original && pad.Enabled && !pad.ReadOnly &&
                   !pad.Modified && pad.SelectionLength == 0 && pad.SelectionStart == 0 &&
                   String.Equals(pad.Text, value, StringComparison.Ordinal);
        }

        public bool Owned {
            get {
                VerifyThread();
                if (phase != Phase.Active) return false;
                if (!Safe(expected)) TakeOver();
                return phase == Phase.Active;
            }
        }

        public void TakeOver() {
            VerifyThread();
            phase = Phase.Closed;
            expected = null;
        }

        public void Seal() { TakeOver(); }

        public bool Apply(string literal) {
            VerifyThread();
            if (phase != Phase.Fresh) return false;
            if (String.IsNullOrWhiteSpace(literal) || literal.Length > pad.MaxLength ||
                !Safe(String.Empty) || phase != Phase.Fresh) {
                TakeOver();
                return false;
            }
            foreach (char c in literal) {
                if (Char.IsControl(c) || c == '\u2028' || c == '\u2029') {
                    TakeOver();
                    return false;
                }
            }
            return Change(Phase.Applying, literal);
        }

        public bool Retract() {
            VerifyThread();
            if (!Owned) {
                TakeOver();
                return false;
            }
            return Change(Phase.Retracting, String.Empty);
        }

        bool Change(Phase operation, string value) {
            phase = operation;
            expected = value;
            sawChange = false;
            allowSetText = true;
            try {
                pad.WriteOnce(value);
                if (phase != operation || !sawChange) return false;
                if (!Safe(value) || phase != operation) return false;
                if (operation == Phase.Applying) phase = Phase.Active;
                return true;
            } finally {
                allowSetText = false;
                // Failed writes and all retractions consume the lease. In particular,
                // never repair a mismatch by writing over a reentrant edit.
                if (phase == operation) TakeOver();
            }
        }

        sealed class Pad : TextBox {
            readonly PadLease owner;

            public Pad(PadLease lease) { owner = lease; }
            public void WriteOnce(string value) { base.Text = value; }

            void Manual() {
                if (owner != null && owner.phase != Phase.Initializing) owner.TakeOver();
            }

            public override string Text {
                get { return base.Text; }
                set { Manual(); base.Text = value; }
            }

            protected override void OnTextChanged(EventArgs e) {
                if (owner != null && (owner.phase == Phase.Applying ||
                    owner.phase == Phase.Retracting) && !owner.sawChange &&
                    String.Equals(base.Text, owner.expected, StringComparison.Ordinal))
                    owner.sawChange = true;
                else
                    Manual();
                // Consume the expected event *before* notifying arbitrary listeners.
                base.OnTextChanged(e);
            }

            protected override void OnHandleDestroyed(EventArgs e) {
                Manual();
                base.OnHandleDestroyed(e);
            }

            protected override void WndProc(ref Message m) {
                // A native EDIT has no SelectionChanged event. Revoke on the
                // selection request even if it is reversed before the next poll.
                switch (m.Msg) {
                    case 0x000C: // WM_SETTEXT: admit one native write, never a nested one.
                        if (owner != null && owner.allowSetText) owner.allowSetText = false;
                        else Manual();
                        break;
                    case 0x00B1: // EM_SETSEL
                    case 0x00C2: // EM_REPLACESEL
                    case 0x0100: case 0x0102: case 0x0104: // key / char / system key
                    case 0x010D: case 0x010F: // IME composition
                    case 0x0201: case 0x0203: case 0x0204: case 0x0207: // mouse
                    case 0x0246: // WM_POINTERDOWN
                    case 0x0300: case 0x0302: case 0x0303: // text mutation
                        Manual();
                        break;
                }
                base.WndProc(ref m);
            }
        }
    }
}
