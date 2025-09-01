using System.Globalization;
using System.Text.RegularExpressions;
using API.Controllers;
using HVO.Domain;
using Quartz.Util;

namespace API.Validator;

public static class ProtocolValidator
{
    public static async Task<bool> ValidateProtocol(ProtocolModel protocol, List<Schema> shemalist, string[] userGroups, ILogger<ProtocolController> _logger)
    {
        for (var i = 0; i < protocol.Schema.Count; i++)
        {
            _logger.LogDebug(protocol.Schema[i].Name);
            _logger.LogDebug(shemalist[i].Name);
            //find if the name of the shemna exists in the list and return index if not return -1
            var sIndex = shemalist.FindIndex(x => x.Name.Equals(protocol.Schema[i].Name));
            if (sIndex == -1)
            {
                _logger.LogDebug("Schema name is not the same");
                return false;
            }

            //compare the elements of the schema
            for (var j = 0; j < protocol.Schema[sIndex].Elements.Count; j++)
            {
                var element = protocol.Schema[i].Elements[j];
                //find the element by ID and return the index if not found return -1
                var revIndex = shemalist[sIndex].Elements.FindIndex(x => x.ID.Equals(element.ID));
                if (revIndex == -1)
                {
                    _logger.LogDebug("Element ID is not the same");
                    return false;
                }
                var revElement = shemalist[sIndex].Elements[revIndex];
                if (!ValidateByElementType(element, revElement, protocol.markAsDraft ??= false, _logger))
                {
                    _logger.LogDebug("Element is not valid");
                    return false;
                }
            }
        }

        return true;
    }

    private static bool ValidateByElementType(FilledElements element, Element revElement, bool draft, ILogger<ProtocolController> _logger)
    {
        //compare if the elements are the same
        if (!element.ID.Equals(revElement.ID))
        {
            _logger.LogDebug("Element ID is not the same");
            return false;
        }

        if (revElement.Type.Equals("Text"))
        {
            if (!ValidateText(revElement, element, draft))
            {
                _logger.LogDebug("Text is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Singleselect"))
        {
            if (!ValidateSingelselect(element, revElement, draft))
            {
                _logger.LogDebug("Singleselect is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Multiselect"))
        {
            if (!ValidateMultiselect(revElement, element, draft))
            {
                _logger.LogDebug("Multiselect is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("MultipleUser"))
        {
            if (element.Value.IsNullOrEmpty() && checkMandeatory(element, revElement, draft) && !element.Value.FirstOrDefault().IsNullOrWhiteSpace())
            {
                _logger.LogDebug("MultipleUser is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("SingleUser"))
        {
            if (element.Value.IsNullOrEmpty() && checkMandeatory(element, revElement, draft) && !element.Value.FirstOrDefault().IsNullOrWhiteSpace())
            {
                _logger.LogDebug("SingleUser is not valid");
                return false;
            }
            if (element.Value.Count > 1)
            {
                _logger.LogDebug("SingleUser is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Time"))
        {
            if (!ValidateTime(element, revElement, draft))
            {
                _logger.LogDebug("Time is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Date"))
        {
            if (!ValidateDate(element, revElement, draft, _logger))
            {
                _logger.LogDebug("Date is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Timestamp"))
        {
            if (!ValidateTimestamp(element, revElement, draft))
            {
                _logger.LogDebug("Timestamp is not valid");
                return false;
            }
        }
        else if (revElement.Type.Equals("Signature"))
        {

        }
        else
        {
            return false;
        }

        return true;
    }

    private static bool ValidateTime(FilledElements element, Element revElement, bool draft)
    {
        if (element.Value.FirstOrDefault().IsNullOrWhiteSpace() && checkMandeatory(element, revElement, draft))
        {
            return false;
        }

        if (!element.Value.IsNullOrEmpty() && !element.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            if (!DateTime.TryParse(element.Value.FirstOrDefault(), null, DateTimeStyles.RoundtripKind, out _))
            {
                return false;
            }
        }

        return true;
    }
    private static bool ValidateDate(FilledElements element, Element revElement, bool draft, ILogger<ProtocolController> _logger)
    {
        if (element.Value.FirstOrDefault().IsNullOrWhiteSpace() && checkMandeatory(element, revElement, draft))
        {
            return false;
        }

        if (!element.Value.IsNullOrEmpty() && !element.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            if (!DateTime.TryParse(element.Value.FirstOrDefault(), null, DateTimeStyles.RoundtripKind, out _))
            {
                _logger.LogDebug("Date parsing is not valid");
                return false;
            }
        }

        return true;
    }

    private static bool ValidateTimestamp(FilledElements element, Element revElement, bool draft)
    {
        if ((element.Value.IsNullOrEmpty() || element.Value.FirstOrDefault().IsNullOrWhiteSpace()) && checkMandeatory(element, revElement, draft))
        {
            return false;
        }

        return DateTime.TryParse(element.Value.FirstOrDefault(), null, DateTimeStyles.RoundtripKind, out _) || (element.Value.IsNullOrEmpty() && element.Value.FirstOrDefault().IsNullOrWhiteSpace());
    }

    private static bool ValidateMultiselect(Element revElement, FilledElements element, bool draft)
    {
        if ((element.Value.IsNullOrEmpty() || element.Value.FirstOrDefault().IsNullOrWhiteSpace()) && checkMandeatory(element, revElement, draft))
        {
            return false;
        }
        if (revElement.OwnText == true)
        {
            return true;
        }

        foreach (var value in element.Value)
        {
            if (revElement.Options != null && !revElement.Options.Contains(value, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidateSingelselect(FilledElements element, Element revElement, bool draft)
    {
        if ((element.Value.IsNullOrEmpty() || element.Value.FirstOrDefault().IsNullOrWhiteSpace()) &&
            checkMandeatory(element, revElement, draft))
        {
            return false;
        }
        if (!element.Value.Count.Equals(1))
        {
            return false;
        }
        //check if the value is in the options of the element and if the element can accept own text if not return false
        if (revElement.Options != null && !revElement.Options.Contains(element.Value.FirstOrDefault(), StringComparer.Ordinal) && !(revElement.OwnText != null && (bool)revElement.OwnText))
        {
            return false;
        }

        return true;
    }

    private static bool ValidateText(Element revElement, FilledElements element, bool draft)
    {
        if (element.Value.FirstOrDefault().IsNullOrWhiteSpace() && checkMandeatory(element, revElement, draft))
        {
            return false;
        }

        if (revElement.OwnText == true || revElement.Regex.IsNullOrWhiteSpace())
        {
            return true;
        }

        //check if the text is correct by regex
        return Regex.IsMatch(element.Value.FirstOrDefault(), revElement.Regex, RegexOptions.None,
            TimeSpan.FromSeconds(1));
    }

    // Temporary Alternative as IsNullOrEmpty seems to have been removed
    private static bool IsNullOrEmpty<T>(this IEnumerable<T>? enumerable)
    {
        if (enumerable == null)
        {
            return true;
        }

        return !enumerable.Any();
    }

    private static bool checkMandeatory(FilledElements element, Element revElement, bool draft)
    {
        if (draft)
        {
            return false;
        }
        if (element.DeactivateMandatory == true && revElement.AbleToDeactivateMandatory == true)
        {
            return false;
        }

        if (revElement.Mandatory != null)
        {
            return (bool)revElement.Mandatory;
        }

        return false;
    }
}
