using System;

namespace API.Models
{
    public class OdometerEndValue
    {
        public string TemplateId { get; set; }
        public string ElementId { get; set; }
        public string Vehicle { get; set; }
        public string? End { get; set; }
        public string usedLastInProtocolWithId { get; set; }
        public DateTime usedLastAtDate { get; set; }
    }
}
