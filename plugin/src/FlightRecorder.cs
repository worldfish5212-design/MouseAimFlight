// FlightRecorder.cs - the last minute of flight at physics rate, written to CSV on demand (RecorderKey, F10).
// Used to tune the instructor against the real aircraft: attitude, body rates, the instructor's internals, the
// stock stick input, what the mod wrote, and what the game's fly-by-wire made of it.
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace MouseAimFlight
{
    internal sealed class FlightRecorder
    {
        public const int Capacity = 3600; // 60 s at the game's 60 Hz physics step

        public static readonly string[] Columns =
        {
            "t", "dt", "instructor", "view", "speed", "radarAlt", "aoa", "bank", "pitchAngle", "heading",
            "rollRate", "pitchRate", "yawRate", "gForce", "aimAz", "aimEl",
            "offAngle", "rollErr", "bankW", "aimRate", "ground", "pitchScale", "rollScale", "push", "manual",
            "stockPitch", "stockRoll", "stockYaw", "instrPitch", "instrRoll", "instrYaw", "outPitch", "outRoll", "outYaw",
            "fbwPitch", "fbwRoll", "fbwYaw", "fbwTargetPitchRate", "fbwRemap",
            "rollRateCmd", "rollAuthLearned", "rollRatePerStick", "fbwActive",
            "rollDampLearned", "rollRateEff", "pilotG", "bloodPressure", "gLimit", "pullLimit", "groundGuard", "helo",
            "slip", "track", "pitchCap", "rollHold", "pitchRatePerStick",
            "aileronPower", "aileronDamping", "rollTrim", "rollPush", "bankLimit"
        };

        public static readonly int ColFbwPitch = Array.IndexOf(Columns, "fbwPitch");
        public static readonly int ColFbwRoll = Array.IndexOf(Columns, "fbwRoll");
        public static readonly int ColFbwYaw = Array.IndexOf(Columns, "fbwYaw");
        public static readonly int ColFbwTarget = Array.IndexOf(Columns, "fbwTargetPitchRate");
        public static readonly int ColFbwRemap = Array.IndexOf(Columns, "fbwRemap");

        private readonly float[,] data = new float[Capacity, Columns.Length];
        private readonly float[] row = new float[Columns.Length];
        private int head;   // next slot to write
        private int count;

        public int Count { get { return count; } }

        public void Clear()
        {
            head = 0;
            count = 0;
        }

        /// <summary>Scratch row to fill before calling Commit. Unset values stay NaN.</summary>
        public float[] Begin()
        {
            for (int i = 0; i < row.Length; i++) row[i] = float.NaN;
            return row;
        }

        public void Commit()
        {
            for (int i = 0; i < row.Length; i++) data[head, i] = row[i];
            head = (head + 1) % Capacity;
            if (count < Capacity) count++;
        }

        /// <summary>Fills a column of the most recent sample (values that only exist one physics step later).</summary>
        public void SetLast(int column, float value)
        {
            if (count == 0 || column < 0) return;
            int last = (head - 1 + Capacity) % Capacity;
            data[last, column] = value;
        }

        public void Save(string path, string header)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                w.Write(header);
                w.WriteLine(string.Join(",", Columns));
                int start = (head - count + Capacity) % Capacity;
                StringBuilder sb = new StringBuilder(256);
                for (int k = 0; k < count; k++)
                {
                    int r = (start + k) % Capacity;
                    sb.Length = 0;
                    for (int c = 0; c < Columns.Length; c++)
                    {
                        if (c > 0) sb.Append(',');
                        float v = data[r, c];
                        if (!float.IsNaN(v)) sb.Append(v.ToString("0.#####", ci));
                    }
                    w.WriteLine(sb.ToString());
                }
            }
        }

        /// <summary>name=value list of every instance field of an object (for the CSV header).</summary>
        public static string DumpFields(object o)
        {
            if (o == null) return "null";
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            foreach (FieldInfo f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object v;
                try { v = f.GetValue(o); }
                catch (Exception) { continue; }
                if (v != null && !(v is ValueType) && !(v is string)) continue; // skip object references
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(f.Name).Append('=').Append(Convert.ToString(v, ci));
            }
            return sb.ToString();
        }
    }
}
