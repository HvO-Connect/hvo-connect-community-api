namespace HVO.Domain.Data;

public static class Regexes
{
    public static List<RegexNameString> GetRegexes()
    {
        return new List<RegexNameString>
        {

            new RegexNameString("Heartrate", @"^(?:0|[1-9]\d?|[12]\d{2}|300)$","bpm"),
            new RegexNameString("Puls", @"^(?:0|[1-9]\d?|[12]\d{2}|300)$", "bpm"),
            new RegexNameString("Temperature", @"^(?:(?:2\d|3\d|4[0-4])(?:[.,]\d{1,2})?|45(?:[.,]0{1,2})?)$", "°C"),
            new RegexNameString("NIBP", @"^(?:(?:[3-9]\d|[12]\d{2}|300)(?:/(?:[1-9]\d|1\d{2}|200))?)$", "mmHg"),
            new RegexNameString("IBP", @"^(?:(?:[3-9]\d|[12]\d{2}|300)(?:/(?:[1-9]\d|1\d{2}|200))?)$", "mmHg"),

            new RegexNameString("Sys", @"^(?:[3-9]\d|[12]\d{2}|300)$", "mmHg"),
            new RegexNameString("Dia", @"^(?:[1-9]\d|1\d{2}|200)$", "mmHg"),

            new RegexNameString("SPO2", @"^(?:100|[1-9]?\d)$", "%"),
            new RegexNameString("SPCO", @"^(?:100|[1-9]?\d(?:[.,]\d{1,2})?)$", "%"),

            new RegexNameString("etCO2", @"^(?:200|1\d{2}|[1-9]?\d)$", "mmHg"),

            new RegexNameString("BZ", @"^(?:(?:0|[1-9]\d{0,2})(?:[.,]\d{1,2})?|HIGH|LOW)$", "mg/dl"),

            new RegexNameString("AF", @"^(?:120|1[01]\d|[1-9]?\d)$", "1/min"),

            // Gender and health insurance card
            new RegexNameString("Gender", @"^[MW]$", ""),
            new RegexNameString("InsuranceIk", @"^\d{9}$", ""),
            new RegexNameString("InsuranceNumber", @"^[A-Z]\d{9}$", ""),
            // Units of the Perfusor field
            new RegexNameString("RateUnit", @"(?i)^(ml/h|ml/min)$", ""),
            new RegexNameString("ConcentrationUnit", @"(?i)^(mg/ml|mcg/ml|ug/ml|%|mmol/l)$", ""),

            // Settings of the ventilation
            new RegexNameString("VentAF", @"^(?:(?:[1-9]\d?|1\d{2})(?:[.,]\d)?|200(?:[.,]0)?)$", "1/min"),
            new RegexNameString("VentVt", @"^(?:0[.,][1-9]\d?|(?:[1-9]\d{0,2}|[1-3]\d{3})(?:[.,]\d{1,2})?|4000(?:[.,]0{1,2})?)$", "ml"),
            new RegexNameString("VentTi", @"^(?:0[.,][1-9]\d?|(?:[1-9]|[1-3]\d)(?:[.,]\d{1,2})?|40(?:[.,]0{1,2})?)$", "s"),
            new RegexNameString("VentTe", @"^(?:0[.,][1-9]\d?|(?:[1-9]|[1-3]\d)(?:[.,]\d{1,2})?|40(?:[.,]0{1,2})?)$", "s"),
            new RegexNameString("VentIE", @"^(?:[1-9]\d?(?:[.,]\d{1,2})?|[12]\d{2}(?:[.,]\d{1,2})?|300(?:[.,]0{1,2})?):(?:[1-9]\d?(?:[.,]\d{1,2})?|[12]\d{2}(?:[.,]\d{1,2})?|300(?:[.,]0{1,2})?)$", ""),
            new RegexNameString("VentFiO2", @"^(?:2[1-9]|[3-9]\d|100)$", "%"),
            new RegexNameString("VentPeep", @"^(?:(?:\d|[1-5]\d)(?:[.,]\d)?|60(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentPinsp", @"^(?:(?:\d|[1-9]\d|1[01]\d|12[0-4])(?:[.,]\d)?|125(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentDeltaPinsp", @"^(?:(?:\d|[1-9]\d|1[01]\d|12[0-4])(?:[.,]\d)?|125(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentDeltaPsupp", @"^(?:(?:\d|[1-9]\d|1[01]\d|12[0-4])(?:[.,]\d)?|125(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentPmax", @"^(?:(?:\d|[1-9]\d|1[01]\d|12[0-4])(?:[.,]\d)?|125(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentFlow", @"^(?:0[.,][1-9]|(?:[1-9]\d?|1\d{2})(?:[.,]\d)?|200(?:[.,]0)?)$", "l/min"),
            new RegexNameString("VentFhf", @"^(?:(?:[1-9]|[12]\d)(?:[.,]\d)?|30(?:[.,]0)?)$", "Hz"),
            new RegexNameString("VentAmplitude", @"^(?:(?:\d|[1-9]\d|1\d{2})(?:[.,]\d)?|200(?:[.,]0)?)$", "mbar/cmH2O"),
            new RegexNameString("VentMap", @"^(?:(?:\d|[1-5]\d)(?:[.,]\d)?|60(?:[.,]0)?)$", "mbar/cmH2O"),
        };
    }
}
