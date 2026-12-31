using BinarySerialization;

namespace Pallasite.API.Core.Models;

public class ItemApplyData
{
    [FieldOrder(1)] public byte Type { get; set; }
    [FieldOrder(2)] public uint Value { get; set; }
}