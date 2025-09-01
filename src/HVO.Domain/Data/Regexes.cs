namespace HVO.Domain.Data;

public static class Regexes
{
    public static List<RegexNameString> GetRegexes()
    {
        return new List<RegexNameString>
        {
            new RegexNameString("Heartrate", "^([0-2]?\\d{1,2}|300)$","bpm"),
            new RegexNameString("Puls", "^([0-2]?\\d{1,2}|300)$", "bpm"),
            new RegexNameString("Temperatur", "^(2[0-9]|3[0-9]|4[0-5])(\\.\\d{1,2})?$", "°C"),
            new RegexNameString("NIBP", "^(?:[1-9]\\d{1,2})(?:/(?:[1-9]\\d{1,2}))?$", "mmHg"),
            new RegexNameString("IBP", "^(?:[1-9]\\d{1,2})(?:/(?:[1-9]\\d{1,2}))?$", "mmHg"),
            new RegexNameString("Sys", "^[1-9]\\d{1,2}$", "mmHg"),
            new RegexNameString("Dia", "^[1-9]\\d{1,2}$", "mmHg"),
            new RegexNameString("SpO2", "^(100|\\d{1,2})$", "%"),
            new RegexNameString("SPCO", "^(100|\\d{1,2})$", "%"),
            new RegexNameString("etCO2", "^(\\d{1,2,3})$", "mmHg"),
            new RegexNameString("BZ", "^\\d{1,3}(\\.\\d{1,2})?|HIGH|LOW$", "mg/dl"),
            new RegexNameString("AF", "^(100|\\d{1,2})$", "1/min"),
            new RegexNameString("Gender", "^(?i)[MWDU]$", ""),
        };
    }
}
