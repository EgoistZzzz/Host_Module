using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        const int WaveChoiceRow = 11, WaveFrequencyRow = 12, WaveRiseRow = 13, WaveHoldRow = 14, WaveFallRow = 15;
        const int ReferenceStatusRow = 16, StartMotionRow = 17, MotionActionsRow = 18, MotionHintRow = 19;
        static readonly string[] WaveNames = { "无", "正弦波", "方波", "梯形波" };

        readonly ComboBox waveChoice = new ComboBox { Name = "MotionWaveform" };
        readonly ReferenceTextBox waveFrequency = new ReferenceTextBox { Name = "WaveFrequency" };
        readonly ReferenceTextBox waveRise = new ReferenceTextBox(), waveHold = new ReferenceTextBox(), waveFall = new ReferenceTextBox();
        bool changingWaveChoices;
        int lastWaveRows = -1;
        bool WaveSupported { get { return modes.SelectedIndex == (int)MotionMode.Speed || modes.SelectedIndex == (int)MotionMode.Position; } }
        MotionWaveKind SelectedWave { get { return WaveSupported && waveChoice.SelectedIndex > 0 ? (MotionWaveKind)waveChoice.SelectedIndex : MotionWaveKind.None; } }

        void BuildWaveFields()
        {
            waveChoice.DropDownStyle = ComboBoxStyle.DropDownList;
            motionGrid.Controls.Add(LabelFor("波形选择"), 0, WaveChoiceRow);
            motionGrid.Controls.Add(Choice(waveChoice), 1, WaveChoiceRow);
            var fields = new[] { waveFrequency, waveRise, waveHold, waveFall };
            var captions = new[] { "波形频率 (Hz)", "上升时间 (s)", "保持时间 (s)", "下降时间 (s)" };
            var defaults = new[] { "1", "1", "1", "1" };
            for (int i = 0; i < fields.Length; i++)
            {
                int row = WaveFrequencyRow + i;
                motionGrid.Controls.Add(LabelFor(captions[i]), 0, row);
                motionGrid.Controls.Add(Edit(fields[i], defaults[i]), 1, row);
                fields[i].TextChanged += delegate { ReferenceEdited(); };
                fields[i].ApplyRequested += delegate { EnterReference(); };
            }
            UpdateWaveChoices();
            waveChoice.SelectedIndexChanged += delegate { if (!changingWaveChoices) ReferenceEdited(); };
        }

        void UpdateWaveChoices()
        {
            int count = modes.SelectedIndex == (int)MotionMode.Speed ? 4 : modes.SelectedIndex == (int)MotionMode.Position ? 3 : 1;
            if (waveChoice.Items.Count == count) return;
            int selected = Math.Max(0, waveChoice.SelectedIndex);
            changingWaveChoices = true;
            try
            {
                waveChoice.Items.Clear();
                for (int i = 0; i < count; i++) waveChoice.Items.Add(WaveNames[i]);
                waveChoice.SelectedIndex = selected < count ? selected : 0;
            }
            finally { changingWaveChoices = false; }
        }

        MotionWaveform ReadWaveform()
        {
            var kind = SelectedWave;
            if (kind == MotionWaveKind.Trapezoid)
                return new MotionWaveform(kind, rise: ReadFloat(waveRise, "上升时间"),
                    hold: ReadFloat(waveHold, "保持时间"), fall: ReadFloat(waveFall, "下降时间"));
            return kind == MotionWaveKind.None ? default(MotionWaveform) : new MotionWaveform(kind, ReadFloat(waveFrequency, "波形频率"));
        }

        void SaveWaveSettings(SessionSettings settings)
        {
            settings.Set("can.wave", waveChoice.SelectedIndex);
            settings.Set("can.waveHz", waveFrequency.Text);
            settings.Set("can.waveRise", waveRise.Text);
            settings.Set("can.waveHold", waveHold.Text);
            settings.Set("can.waveFall", waveFall.Text);
        }

        void LoadWaveSettings(SessionSettings settings)
        {
            LoadChoice(settings, "can.wave", waveChoice);
            waveFrequency.Text = settings.Text("can.waveHz", waveFrequency.Text);
            waveRise.Text = settings.Text("can.waveRise", waveRise.Text);
            waveHold.Text = settings.Text("can.waveHold", waveHold.Text);
            waveFall.Text = settings.Text("can.waveFall", waveFall.Text);
        }
    }
}
