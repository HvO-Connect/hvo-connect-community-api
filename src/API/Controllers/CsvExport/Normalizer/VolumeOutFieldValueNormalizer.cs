using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Normalizer;

public sealed class VolumeOutFieldValueNormalizer
{
    public NumericFieldValueSet Normalize(IReadOnlyList<ResolvedFieldValue> values) =>
        VolumeNormalizationHelper.NormalizeTotalVolumePerProtocol(values);
}
