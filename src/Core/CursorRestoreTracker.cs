using System;

namespace TouchDeck.Core
{
    internal readonly record struct CursorPoint(int X, int Y);

    /// <summary>Tracks the last cursor position outside the deck independently of input message ordering.</summary>
    internal sealed class CursorRestoreTracker
    {
        internal const long EntryGraceMs = 350;
        internal const long MouseEntryGraceMs = 180;
        internal const long RepairTailMs = 160;
        internal CursorPoint? LastOutside { get; private set; }
        bool _onDeck;
        long _enteredAt;
        CursorPoint _current;

        public void Observe(CursorPoint point, bool onDeck, long now)
        {
            if (onDeck && !_onDeck) _enteredAt = now;
            if (!onDeck) LastOutside = point;
            _onDeck = onDeck;
            _current = point;
        }

        public bool CanProtect(PanelMouseMode mode, bool knownTouch, long now)
        {
            if (mode == PanelMouseMode.Off || LastOutside is not CursorPoint prior) return false;
            if (mode == PanelMouseMode.On) return true;
            // Genuine native touch may arrive before or after Windows moves the cursor.
            if (knownTouch) return !_onDeck || now - _enteredAt <= EntryGraceMs;
            // For mouse-only panels, a recent large jump is a better signal than the old single timer sample.
            if (!_onDeck || now - _enteredAt > MouseEntryGraceMs) return false;
            double dx = (double)_current.X - prior.X, dy = (double)_current.Y - prior.Y;
            return dx * dx + dy * dy >= 48 * 48;
        }
    }
}
