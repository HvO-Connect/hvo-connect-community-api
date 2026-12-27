using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Normalizer;

public sealed class VolumeInFieldValueNormalizer
{
    public NumericFieldValueSet Normalize(IReadOnlyList<ResolvedFieldValue> values) =>
        VolumeNormalizationHelper.NormalizeTotalVolumePerProtocol(values);
}
