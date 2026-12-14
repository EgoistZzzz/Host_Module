using System.Globalization;

namespace MotorHost
{
    internal static class FirmwareVersionDetector
    {
        // The application stores its version as the argument to reverse_bytes in true_version.
        // Match the compiler output and its branch target before treating the immediate as a version.
        internal static string Detect(byte[] image)
        {
            uint found = 0;
            for (int offset = 0; offset + 46 <= image.Length; offset += 2)
            {
                if (HalfWord(image, offset) != 0xB5B0) continue;
                int low = MoveImmediate(image, offset + 2, 0xF240, 0);
                int high = MoveImmediate(image, offset + 6, 0xF2C0, 0);
                if (low < 0 || high < 0) continue;
                int model = high >> 8;
                bool match = model == 0x3C ? MatchesE518(image, offset) :
                    (model == 0x37 || model == 0x50 || model == 0x64 || model == 0x7D) && MatchesH757(image, offset);
                if (!match) continue;
                if (found != 0) return null;
                found = ((uint)high << 16) | (uint)low;
            }
            return found == 0 ? null : found.ToString("X8", CultureInfo.InvariantCulture).Insert(6, ".").Insert(4, ".").Insert(2, ".");
        }

        static bool MatchesH757(byte[] data, int start)
        {
            int reverse = CallTarget(data, start + 10);
            // REV r0,r0 / BX lr. After the call, the function compares the stored version.
            return reverse >= 0 && reverse + 4 <= data.Length &&
                HalfWord(data, reverse) == 0xBA00 && HalfWord(data, reverse + 2) == 0x4770 &&
                MoveImmediate(data, start + 14, 0xF240, 1) >= 0 &&
                IsRamHighHalf(MoveImmediate(data, start + 18, 0xF2C0, 1)) &&
                HalfWord(data, start + 22) == 0x6809 && HalfWord(data, start + 24) == 0x6809 &&
                HalfWord(data, start + 26) == 0x4281 && HalfWord(data, start + 28) == 0xBF08 &&
                HalfWord(data, start + 30) == 0xBDB0 &&
                // Flash address 0x08019000 in the version-writing path.
                MoveImmediate(data, start + 38, 0xF240, 5) == 0x9000 &&
                MoveImmediate(data, start + 42, 0xF2C0, 5) == 0x0801;
        }

        static bool MatchesE518(byte[] data, int start)
        {
            if (HalfWord(data, start + 10) != 0x2100) return false; // high word of the 64-bit argument
            int reverse = CallTarget(data, start + 12);
            return reverse >= 0 && reverse + 8 <= data.Length &&
                HalfWord(data, reverse) == 0xBA0A && HalfWord(data, reverse + 2) == 0xBA01 &&
                HalfWord(data, reverse + 4) == 0x4610 && HalfWord(data, reverse + 6) == 0x4770 &&
                MoveImmediate(data, start + 16, 0xF240, 2) >= 0 &&
                IsRamHighHalf(MoveImmediate(data, start + 20, 0xF2C0, 2)) &&
                HalfWord(data, start + 24) == 0x6812 && MoveImmediate(data, start + 26, 0xF240, 5) >= 0 &&
                HalfWord(data, start + 30) == 0x6812 && IsRamHighHalf(MoveImmediate(data, start + 32, 0xF2C0, 5)) &&
                HalfWord(data, start + 36) == 0x428A && HalfWord(data, start + 38) == 0xE9C5 &&
                HalfWord(data, start + 40) == 0x0100 && HalfWord(data, start + 42) == 0xBF08 &&
                HalfWord(data, start + 44) == 0xBDB0;
        }

        static bool IsRamHighHalf(int value) { return value >= 0x2000 && value < 0x4000; }

        static int HalfWord(byte[] data, int offset) { return data[offset] | (data[offset + 1] << 8); }

        static int MoveImmediate(byte[] data, int offset, int opcode, int register)
        {
            int first = HalfWord(data, offset), second = HalfWord(data, offset + 2);
            if ((first & 0xFBF0) != opcode || (second & 0x8F00) != register << 8) return -1;
            return ((first & 15) << 12) | (((first >> 10) & 1) << 11) | (((second >> 12) & 7) << 8) | (second & 255);
        }

        static int CallTarget(byte[] data, int offset)
        {
            int first = HalfWord(data, offset), second = HalfWord(data, offset + 2);
            if ((first & 0xF800) != 0xF000 || (second & 0xD000) != 0xD000) return -1;
            int s = (first >> 10) & 1;
            int i1 = 1 ^ ((second >> 13) & 1) ^ s;
            int i2 = 1 ^ ((second >> 11) & 1) ^ s;
            int displacement = (s << 24) | (i1 << 23) | (i2 << 22) | ((first & 0x3FF) << 12) | ((second & 0x7FF) << 1);
            if (s != 0) displacement -= 1 << 25;
            return offset + 4 + displacement;
        }
    }
}
