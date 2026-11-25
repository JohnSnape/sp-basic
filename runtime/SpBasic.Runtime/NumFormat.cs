// STR$ for SINGLE/DOUBLE and the PRINT USING engine.
// Ported from QB64-PE libqb (qbs_str.cpp, libqb.cpp print_using), MIT licence,
// Copyright 2007-2022 Galleon & The QB64 Team, 2022-2023 QB64 Phoenix Edition Team.
// See THIRD-PARTY-NOTICES.md.
using System;
using System.Globalization;
using System.Text;

namespace SpBasic.Runtime
{
    public static class NumFormat
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>C's "% .{prec}E" with a three-digit exponent, as the libqb code expects.</summary>
        static char[] SciBuf(double v, int prec)
        {
            string s = v.ToString("E" + prec, Inv);          // e.g. -1.234560E+020 (.NET: 3-digit exponent)
            if (s[0] != '-') s = " " + s;
            // normalise exponent to exactly 3 digits
            int e = s.IndexOf('E');
            string mant = s.Substring(0, e + 2);
            string exp = s.Substring(e + 2).TrimStart('0');
            if (exp.Length < 3) exp = exp.PadLeft(3, '0');
            return (mant + exp).ToCharArray();
        }

        /// <summary>C's "% .{n}f".</summary>
        static string Fixed(double v, int n)
        {
            string s = v.ToString("F" + n, Inv);
            if (s[0] != '-') s = " " + s;
            return s;
        }

        static string CullLeadingZero(string s)
        {
            if (s.Length > 2 && s[1] == '0') return s.Substring(0, 1) + s.Substring(2);
            return s;
        }

        /// <summary>STR$ of a SINGLE (libqb qbs_str(float)).</summary>
        public static string Single(float value)
        {
            char[] b = SciBuf(value, 6);                      // " d.ddddddE+eee" = 14 chars
            int digits = 7;
            for (int i = 8; i >= 1; i--)
            {
                if (b[i] == '0') digits--;
                else if (b[i] != '.') break;
            }
            if (digits == 0) return " 0";
            int exponent = (b[11] - 48) * 100 + (b[12] - 48) * 10 + (b[13] - 48);
            if (b[10] == '-') exponent = -exponent;
            if (exponent <= 6 && (exponent - digits) >= -8)
            {
                int n = -(exponent - digits + 1);
                if (n < 0) n = 0;
                return CullLeadingZero(Fixed(value, n));
            }
            var o = new StringBuilder();
            int i2 = digits + 2;
            if (digits == 1) i2--;
            for (int i = 0; i < i2; i++) o.Append(b[i]);
            o.Append(b[9]).Append(b[10]);
            int start = Math.Abs(exponent) > 99 ? 11 : 12;
            for (int i = start; i <= 13; i++) o.Append(b[i]);
            return o.ToString();
        }

        /// <summary>STR$ of a DOUBLE (libqb qbs_str(double)).</summary>
        public static string Double(double value)
        {
            char[] b = SciBuf(value, 15);                     // " d.dddddddddddddddE+eee" = 23 chars
            if (b[17] == '9')
            {
                char[] b2 = SciBuf(value, 14);
                Array.Copy(b2, b, 17);
                b[17] = '0';
            }
            b[18] = 'D';
            int digits = 16;
            for (int i = 17; i >= 1; i--)
            {
                if (b[i] == '0') digits--;
                else if (b[i] != '.') break;
            }
            if (digits == 0) return " 0";
            int exponent = (b[20] - 48) * 100 + (b[21] - 48) * 10 + (b[22] - 48);
            if (b[19] == '-') exponent = -exponent;
            if (exponent <= 15 && (exponent - digits) >= -17)
            {
                int n = -(exponent - digits + 1);
                if (n < 0) n = 0;
                return CullLeadingZero(Fixed(value, n));
            }
            var o = new StringBuilder();
            int i2 = digits + 2;
            if (digits == 1) i2--;
            for (int i = 0; i < i2; i++) o.Append(b[i]);
            o.Append(b[18]).Append(b[19]);
            int start = Math.Abs(exponent) > 99 ? 20 : 21;
            for (int i = start; i <= 22; i++) o.Append(b[i]);
            return o.ToString();
        }

        // ================= PRINT USING =================

        /// <summary>Format all items with one PRINT USING format string, cycling through the
        /// format as libqb does. Items are short, int, float, double or string.</summary>
        public static string Using(string format, object[] items)
        {
            var u = new UsingEngine(format);
            var dest = new StringBuilder();
            int s = 0;
            foreach (var item in items)
            {
                s = u.One(s, dest, item);
            }
            // flush literal text that follows the last field, up to the next field
            if (items.Length > 0) u.Trailing(s, dest);
            return dest.ToString();
        }

        sealed class UsingEngine
        {
            readonly string f;
            readonly int len;
            // the number being formatted (libqb pu_*)
            char[] dig = new char[600];
            int ndig, dp;
            bool neg;
            char expChar = 'E';

            public UsingEngine(string format) { f = format; len = format.Length; }

            void LoadInteger(long v)
            {
                neg = v < 0;
                string s = Math.Abs((decimal)v).ToString(Inv);
                ndig = s.Length;
                s.CopyTo(0, dig, 0, ndig);
                dp = 0;
            }

            void LoadReal(double v)
            {
                // exact decimal expansion like C's "% .255E"
                string s = v.ToString("E255", Inv);
                neg = s[0] == '-';
                int i = neg ? 1 : 0;
                ndig = 0; dp = 0;
                while (i < s.Length && char.IsDigit(s[i])) dig[ndig++] = s[i++];
                if (i >= s.Length || s[i] != '.') throw new QbError(5);
                i++;
                while (i < s.Length && char.IsDigit(s[i])) { dig[ndig++] = s[i++]; dp--; }
                i++; // E
                bool negExp = false;
                if (s[i] == '-') { negExp = true; i++; }
                else if (s[i] == '+') i++;
                long exp = 0;
                while (i < s.Length) exp = exp * 10 + (s[i++] - 48);
                if (negExp) exp = -exp;
                dp += (int)exp;
            }

            /// <summary>Emit literals then one item; returns the new format position.</summary>
            public int One(int s, StringBuilder dest, object item)
            {
                string str = null;
                int type;
                if (item is string st) { str = st; type = 2; }
                else
                {
                    type = 1;
                    expChar = 'E';
                    switch (item)
                    {
                        case short v: LoadInteger(v); break;
                        case int v: LoadInteger(v); break;
                        case long v: LoadInteger(v); break;
                        case float v: LoadReal(v); break;
                        case double v: LoadReal(v); expChar = 'D'; break;
                        default: throw new QbError(13);
                    }
                }
                return Scan(s, dest, type, str, s);
            }

            /// <summary>After the last item: copy literal characters up to the next field.</summary>
            public void Trailing(int s, StringBuilder dest)
            {
                if (s == 0) return;
                Scan(s, dest, 0, null, s);
            }

            int Scan(int s, StringBuilder dest, int type, string puStr, int s2)
            {
                bool rounded;
                int x;
                int leadingPlus, dollarSign, asteriskSpaces, digitsBefore, commas;
                int decimalPoint, digitsAfter, trailingPlus, exponentDigits, trailingMinus;
                int digitsAndCommasBefore, leadingZero, stage;
                int z, z2, z3, z4, ii;
                int extraSignSpace, cantFit;
                char c;
                StringBuilder buf;
                string expStr;
                char fill;

            scan:
                rounded = false;
            rounded_repass:
                x = s - 1;
                leadingPlus = 0; dollarSign = 0; asteriskSpaces = 0; digitsBefore = 0; commas = 0;
                decimalPoint = 0; digitsAfter = 0; trailingPlus = 0; exponentDigits = 0; trailingMinus = 0;
                digitsAndCommasBefore = 0; leadingZero = 0; stage = 0;

            nextchar:
                x++;
                if (x < len)
                {
                    c = f[x];
                    int chrsleft = len - x;
                    if (stage >= 2 && stage <= 4)
                    {
                        if (c == '+') { trailingPlus = 1; x++; goto numeric_spacer; }
                        if (c == '-') { trailingMinus = 1; x++; goto numeric_spacer; }
                    }
                    if (stage >= 2 && stage <= 3)
                    {
                        if (chrsleft >= 5 && string.CompareOrdinal(f, x, "^^^^^", 0, 5) == 0)
                        { exponentDigits = 3; stage = 4; x += 4; goto nextchar; }
                        if (chrsleft >= 4 && string.CompareOrdinal(f, x, "^^^^", 0, 4) == 0)
                        { exponentDigits = 2; stage = 4; x += 3; goto nextchar; }
                    }
                    if (stage == 3 && c == '#') { digitsAfter++; goto nextchar; }
                    if (stage == 2 && c == ',') { commas = 1; digitsBefore++; goto nextchar; }
                    if (stage <= 2)
                    {
                        if (c == '#') { digitsBefore++; stage = 2; goto nextchar; }
                        if (c == '.') { decimalPoint = 1; stage = 3; goto nextchar; }
                    }
                    if (stage <= 1)
                    {
                        if (chrsleft >= 3 && c == '*' && f[x + 1] == '*' && f[x + 2] == '$')
                        { asteriskSpaces = 1; digitsBefore = 2; dollarSign = 1; stage = 2; x += 2; goto nextchar; }
                        if (chrsleft >= 2)
                        {
                            if (c == '*' && f[x + 1] == '*') { asteriskSpaces = 1; digitsBefore = 2; stage = 2; x++; goto nextchar; }
                            if (c == '$' && f[x + 1] == '$') { dollarSign = 1; digitsBefore = 1; stage = 2; x++; goto nextchar; }
                        }
                    }
                    if (stage == 0 && c == '+') { leadingPlus = 1; stage = 1; goto nextchar; }
                }
            numeric_spacer:
                if (stage <= 1) goto invalid_numeric_format;
                if (digitsBefore == 0 && digitsAfter == 0) goto invalid_numeric_format;
                if (type == 0) return s;
                if (type == 2) throw new QbError(13);

                extraSignSpace = 0;
                if (exponentDigits != 0)
                {
                    if (leadingPlus == 0 && trailingPlus == 0 && trailingMinus == 0)
                    {
                        digitsBefore--;
                        if (digitsBefore == -1)
                        {
                            digitsAfter--;
                            digitsBefore = 0;
                            if (digitsAfter == 0) { decimalPoint = 0; digitsBefore++; }
                        }
                        extraSignSpace = 1;
                    }
                }
                else
                {
                    if (neg && leadingPlus == 0 && trailingPlus == 0 && trailingMinus == 0)
                    { digitsBefore--; extraSignSpace = 1; }
                    if (commas != 0)
                    {
                        digitsAndCommasBefore = digitsBefore;
                        ii = digitsBefore / 4;
                        digitsBefore -= ii;
                    }
                }

                if (digitsBefore == 0 && ndig + dp == 1 && dig[0] == '0') dp--;

                cantFit = 0;
                expStr = "";
                if (exponentDigits != 0)
                {
                    if (extraSignSpace != 0 && !neg && digitsBefore <= 0)
                    {
                        extraSignSpace = 0;
                        digitsBefore++;
                        if (digitsBefore == 1 && digitsAfter > 0) { digitsBefore--; extraSignSpace = 2; }
                    }
                    if (digitsBefore == 0 && digitsAfter == 0) { cantFit = 1; digitsBefore = 1; }
                    z2 = ndig + dp - 1;
                    z3 = digitsBefore != 0 ? digitsBefore - 1 : -1;
                    z = z2 - z3;
                    expStr = Math.Abs(z).ToString(Inv);
                    z2 = expStr.Length;
                    if (z2 > exponentDigits) { cantFit = 1; exponentDigits = z2; }
                }
                else
                {
                    z2 = 0;
                    z = ndig + dp;
                    if (digitsBefore < z)
                    {
                        digitsBefore = z;
                        cantFit = 1;
                        if (commas != 0) digitsAndCommasBefore = digitsBefore + (digitsBefore - 1) / 3;
                    }
                }

                buf = new StringBuilder();
                ii = 0;
                fill = asteriskSpaces != 0 ? '*' : ' ';
                if (cantFit != 0) buf.Append('%');
                if (leadingPlus != 0) buf.Append(neg ? '-' : '+');

                if (exponentDigits != 0)
                {
                    if (dollarSign != 0) buf.Append('$');
                    if (extraSignSpace != 0) buf.Append(neg ? '-' : extraSignSpace == 2 ? '0' : ' ');
                    for (z3 = 0; z3 < digitsBefore; z3++) buf.Append(ii < ndig ? dig[ii++] : '0');
                    if (decimalPoint != 0) buf.Append('.');
                    for (z3 = 0; z3 < digitsAfter; z3++) buf.Append(ii < ndig ? dig[ii++] : '0');
                    if (!rounded && ii < ndig && dig[ii] >= '5')
                    {
                        RoundUp(ii);
                        rounded = true;
                        goto rounded_repass_keep;
                    }
                    buf.Append(expChar);
                    buf.Append(z >= 0 ? '+' : '-');
                    for (z3 = 0; z3 < exponentDigits - z2; z3++) buf.Append('0');
                    buf.Append(expStr);
                }
                else
                {
                    if (commas == 0) digitsAndCommasBefore = digitsBefore;
                    z = ndig + dp;
                    z4 = 0;
                    if (z < 0) z4 = -z;
                    if (commas != 0) z = z + (z - 1) / 3;
                    if (z < 0) z = 0;
                    z2 = digitsAndCommasBefore - z;
                    if (z == 0 && z2 > 0) { leadingZero = 1; z2--; }
                    for (z3 = 0; z3 < z2; z3++) buf.Append(fill);
                    if (extraSignSpace != 0) buf.Append('-');
                    if (dollarSign != 0) buf.Append('$');
                    if (leadingZero != 0) buf.Append('0');
                    for (z3 = 0; z3 < z; z3++)
                    {
                        if (commas != 0 && ((z - z3) & 3) == 0) buf.Append(',');
                        else buf.Append(ii < ndig ? dig[ii++] : '0');
                    }
                    if (decimalPoint != 0) buf.Append('.');
                    for (z3 = 0; z3 < digitsAfter; z3++)
                    {
                        if (z4 != 0) { z4--; buf.Append('0'); }
                        else buf.Append(ii < ndig ? dig[ii++] : '0');
                    }
                    if (!rounded && ii < ndig && dig[ii] >= '5')
                    {
                        RoundUp(ii);
                        rounded = true;
                        goto rounded_repass_keep;
                    }
                }

                if (trailingPlus != 0) buf.Append(neg ? '-' : '+');
                if (trailingMinus != 0) buf.Append(neg ? '-' : ' ');
                dest.Append(buf);

                s = x;
                type = 0;
                if (s >= len) return 0;
                goto scan;

            rounded_repass_keep:
                // libqb jumps back to rounded_repass with rounded=1 kept
                goto rounded_repass;

            invalid_numeric_format:
                x = s;
                if (x < len)
                {
                    c = f[x];
                    int stringSize = 0;
                    if (c == '&') stringSize = -1;
                    if (c == '!') stringSize = 1;
                    if (c == '\\')
                    {
                        z = 1;
                        x++;
                    get_str_fmt:
                        if (x >= len) goto invalid_string_format;
                        c = f[x];
                        z++;
                        if (c == ' ') { x++; goto get_str_fmt; }
                        if (c != '\\') goto invalid_string_format;
                        stringSize = z;
                    }
                    if (stringSize != 0)
                    {
                        if (type == 0) return s;
                        if (type == 1) throw new QbError(13);
                        if (stringSize != -1)
                        {
                            s += stringSize;
                            for (z = 0; z < stringSize; z++) dest.Append(z < puStr.Length ? puStr[z] : ' ');
                        }
                        else
                        {
                            dest.Append(puStr);
                            s++;
                        }
                        type = 0;
                        if (s >= len) return 0;
                        goto scan;
                    }
                }
            invalid_string_format:
                if (f[s] == '_' && s < len - 1) s++;
                dest.Append(f[s]);
                s++;
                if (s >= len)
                {
                    s = 0;
                    if (type == 0) return s;
                    if (s2 == 0) throw new QbError(5);
                    s2 = 0;
                }
                goto scan;
            }

            void RoundUp(int ii)
            {
                int z = ii - 1;
                Array.Copy(dig, 0, dig, 1, ndig);
                dig[0] = '0';
                z++;
                while (true)
                {
                    dig[z]++;
                    if (dig[z] > '9') { dig[z] = '0'; z--; continue; }
                    break;
                }
                if (dig[0] != '0') ndig++;
                else Array.Copy(dig, 1, dig, 0, ndig);
            }
        }
    }
}
