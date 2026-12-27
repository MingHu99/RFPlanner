using System.Globalization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.App.State;

public sealed partial class AppController
{
    /// <summary>Set VVA control voltage (V) directly via its Vctrl->Atten curve, state-aware and undo-coalesceable.</summary>
    public void SetVvaControlVoltageAt(int idx, double voltageV, bool coalesce = false)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return;
        var s = Project.Stages[idx];
        if (s.Kind != StageKind.Attenuator || s.EffectiveAttenuatorType() != AttenuatorType.Vva) return;

        var ev = GetCachedEval();
        if (idx < ev.Stages.Count && ev.Stages[idx].Bypassed) return;

        var curve = s.EffectiveVvaCurve();
        var (minV, maxV, _, _) = curve.Bounds();
        double clampedV = Math.Round(Math.Clamp(voltageV, minV, maxV), 3);
        double attenDb = Math.Round(Math.Clamp(curve.EvaluateAttenDb(clampedV), 0.0, 120.0), 2);
        double targetGain = -attenDb;

        if (idx < ev.Stages.Count && Math.Abs(ev.Stages[idx].StageGainDb - targetGain) < 1e-4)
            return;

        var (baseGainDb, fromS2p, _) = ResolveStageBaseGainDb(idx, s, ev);
        if (coalesce) PushCoalescedUndo($"vva-vctrl:{s.Id}");
        else PushUndo();

        s.VvaCurve ??= curve.Clone();
        s.VvaCurve.ControlVoltageV = clampedV;

        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            double delta = Math.Round((targetGain - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st.StageGainDeltas.Remove(s.Id);
            else st.StageGainDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.AttenState", idx + 1, s.Name, attenDb.ToString("0.##", CultureInfo.InvariantCulture), st.Name);
        }
        else if (fromS2p)
        {
            if (Project.States.Count == 0)
            {
                Project.States.Add(new OperatingState { Name = Loc.Get("Side.NominalState") });
                Project.ActiveState = 0;
            }
            var st0 = Project.States[0];
            double delta = Math.Round((targetGain - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st0.StageGainDeltas.Remove(s.Id);
            else st0.StageGainDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.AttenS2p", idx + 1, s.Name, attenDb.ToString("0.##", CultureInfo.InvariantCulture));
        }
        else
        {
            double oldGain = s.GainDb;
            s.GainDb = targetGain;
            s.NfDb = attenDb;
            ShiftInputReferredOutputIps(s, targetGain - oldGain);
            if (Project.States.Count > 0)
                Project.States[0].StageGainDeltas.Remove(s.Id);
            StatusMessage = Loc.Format("Ctrl.AttenNominal", idx + 1, s.Name, attenDb.ToString("0.##", CultureInfo.InvariantCulture));
        }
        Notify();
    }
}
