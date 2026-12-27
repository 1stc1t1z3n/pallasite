using System.Buffers.Binary;
using System.Numerics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.Types;
using Pallasite.Game.World;

namespace Pallasite.Game.Services;

internal sealed class MapAttributeProvider : IMapAttributeProvider
{
    private readonly IFileProvider _fileProvider;
    private readonly ILogger<MapAttributeProvider> _logger;

    public MapAttributeProvider(IFileProvider fileProvider, ILogger<MapAttributeProvider> logger)
    {
        _fileProvider = fileProvider;
        _logger = logger;
    }

    public async Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
        uint mapHeight, CancellationToken cancellationToken = default)
    {
        var attrPath = $"maps/{mapName}/server_attr";
        var file = _fileProvider.GetFileInfo(attrPath);
        if (!file.Exists)
        {
            _logger.LogDebug("No server_attr file found for map {Map}", mapName);
            return null;
        }

        _logger.LogDebug("Loading cell attributes from file {ServerAttrPath}", attrPath);

        await using var stream = file.CreateReadStream();

        // header contains length and width in sectree units (which are squares of 128x128 attr cells)
        var headerBuffer = new byte[2 * sizeof(int)];
        if (await stream.ReadAtLeastAsync(headerBuffer, headerBuffer.Length, false, cancellationToken) < headerBuffer.Length)
            throw new FatalLoadException($"Map {mapName}: {attrPath} ends before its first sectree");
        var sectreesWidth = BinaryPrimitives.ReadInt32LittleEndian(headerBuffer.AsSpan(0 * sizeof(int), sizeof(int)));
        var sectreesHeight = BinaryPrimitives.ReadInt32LittleEndian(headerBuffer.AsSpan(1 * sizeof(int), sizeof(int)));

        var expectedSectreesWidth = (int)(mapWidth * Map.MAP_UNIT / MapAttributeSet.SECTREE_SIZE);
        var expectedSectreesHeight = (int)(mapHeight * Map.MAP_UNIT / MapAttributeSet.SECTREE_SIZE);
        if (sectreesWidth != expectedSectreesWidth || sectreesHeight != expectedSectreesHeight)
        {
            _logger.LogWarning(
                "{ServerAttrPath} dimensions ({SectreeWidth}x{SectreeHeight}) do not match atlasinfo.txt dimensions ({ExpectedWidth}x{ExpectedHeight})",
                attrPath, sectreesWidth, sectreesHeight, expectedSectreesWidth, expectedSectreesHeight);
        }

#pragma warning disable CA1814 // no multi dimensional arrays - is okay we want a grid here
        var sectrees = new MapAttributeSectree?[sectreesHeight, sectreesWidth];
#pragma warning restore CA1814
        // the same two buffers for every sectree: a realm has thousands of them, 64 KB each when decoded
        var compressedSectree = Array.Empty<byte>();
        var decompressedSectree = new byte[MapAttributeSet.CELLS_PER_SECTREE * sizeof(uint)];
        var uniform = new MapAttributeSectree?[byte.MaxValue + 1]; // many sectrees are all sea, all wall or all free: one object for each kind
        var intBuffer = new byte[4];
        var damaged = 0;
        var firstDamaged = "";
        var seenBits = 0u;

        // info for debug logging only
        long cellsWithKnownFlags = 0;
        var unknownFlagCounts = new Dictionary<int, long>();
        var flagCountsDebugInfo = Enum.GetValues<EMapAttributes>()
            .Where(x => x != EMapAttributes.NONE)
            .ToDictionary(attr => attr, _ => 0L);

        for (var y = 0; y < sectreesHeight; y++)
        {
            for (var x = 0; x < sectreesWidth; x++)
            {
                var blockSize = await stream.ReadAtLeastAsync(intBuffer, intBuffer.Length, false, cancellationToken) == intBuffer.Length
                    ? BinaryPrimitives.ReadInt32LittleEndian(intBuffer)
                    : -1;
                var whole = blockSize >= 0 && blockSize <= file.Length; // a size that cannot be is not worth a buffer
                if (whole)
                {
                    if (compressedSectree.Length < blockSize) compressedSectree = new byte[blockSize];
                    whole = await stream.ReadAtLeastAsync(compressedSectree.AsMemory(0, blockSize), blockSize, false, cancellationToken) == blockSize;
                }

                if (!whole)
                {
                    // nothing after this place can be read: this sectree and all that should follow
                    if (damaged == 0) firstDamaged = $"({x}, {y}): the file ends inside it";
                    damaged += sectrees.Length - (y * sectreesWidth + x);
                    throw Damaged();
                }

                var length = Lzo.DecodeRaw(compressedSectree, blockSize, decompressedSectree);
                if (length != decompressedSectree.Length)
                {
                    if (damaged++ == 0)
                    {
                        firstDamaged = $"({x}, {y}): " + (blockSize == 0 ? "its block is empty"
                            : length < 0 ? "its block is cut, broken or too long"
                            : $"{length} bytes decoded in place of {decompressedSectree.Length}");
                    }

                    continue; // the others are read too, to say how many
                }

                var allCellsAttrs = new byte[MapAttributeSet.CELLS_PER_SECTREE];
                seenBits |= LowBytes(decompressedSectree, allCellsAttrs);

                // saving debug info if server_attr is corrupted or wrong format
                for (var i = 0; i < allCellsAttrs.Length && _logger.IsEnabled(LogLevel.Debug); i++)
                {
                    var cellAttrFlags = (EMapAttributes)BinaryPrimitives.ReadUInt32LittleEndian(decompressedSectree.AsSpan(i * sizeof(uint), sizeof(uint)));
                    var cellHasValidFlag = false;
                    foreach (var flag in flagCountsDebugInfo.Keys.ToList())
                    {
                        if ((cellAttrFlags & flag) == flag)
                        {
                            flagCountsDebugInfo[flag]++;
                            cellHasValidFlag = true;
                        }
                    }

                    if (cellHasValidFlag) cellsWithKnownFlags++;

                    var unknownFlags = cellAttrFlags &
                                       ~flagCountsDebugInfo.Keys.Aggregate(EMapAttributes.NONE,
                                           (acc, attr) => acc | attr);
                    var remaining = (uint)unknownFlags;
                    while (remaining != 0)
                    {
                        var bitPosition = BitOperations.TrailingZeroCount(remaining);
                        unknownFlagCounts.TryGetValue(bitPosition, out var count);
                        unknownFlagCounts[bitPosition] = count + 1;
                        remaining &= remaining - 1;
                    }
                }

                var first = allCellsAttrs[0];
                sectrees[y, x] = allCellsAttrs.AsSpan().ContainsAnyExcept(first)
                    ? new MapAttributeSectree(allCellsAttrs)
                    : uniform[first] ??= new MapAttributeSectree(allCellsAttrs);
            }
        }

        if (damaged > 0) throw Damaged();

        if (seenBits > byte.MaxValue)
        {
            _logger.LogWarning("Map {Map}: cells of {ServerAttrPath} have flags above the low byte (0x{Bits:X8}), which are ignored",
                mapName, attrPath, seenBits & ~(uint)byte.MaxValue);
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            var totalCells = (long)sectreesHeight * sectreesWidth * MapAttributeSet.CELLS_PER_SECTREE;
            var percentage = 100.0 * cellsWithKnownFlags / totalCells;
            _logger.LogDebug(
                "Loaded {ServerAttrPath} {CellSize}x{CellSize2} cell attributes: {Summary} (cells with known flags: {NonZero}/{Total} = {Percentage:F2}%)",
                attrPath, MapAttributeSet.CELL_SIZE, MapAttributeSet.CELL_SIZE,
                string.Join(" ", flagCountsDebugInfo.Select(kv => $"{kv.Key}={kv.Value}")),
                cellsWithKnownFlags, totalCells, percentage);

            if (unknownFlagCounts.Count > 0)
            {
                _logger.LogDebug(
                    "{ServerAttrPath} contains cells with unknown flag bits (LSB being bit 0): {UnknownSummary}",
                    attrPath,
                    string.Join(", ", unknownFlagCounts.Select(kv => $"bit {kv.Key} found in {kv.Value} cells")));
            }
        }

        return new MapAttributeSet(sectreesWidth, sectreesHeight, position, sectrees);

        // it stops the start: as free ground the place would have no walls and no safe zone
        FatalLoadException Damaged() =>
            new($"Map {mapName}: {damaged} of the {sectrees.Length} sectrees of {attrPath} are damaged. The first is {firstDamaged}");
    }

    /// <summary>
    /// The low byte of each cell, where every flag of <see cref="EMapAttributes"/> is; returns the bits any of them had. Out of the async method: there each
    /// variable of the loop is a field, and a realm has hundreds of millions of cells
    /// </summary>
    private static uint LowBytes(ReadOnlySpan<byte> raw, byte[] cells)
    {
        var seen = 0u;
        for (var i = 0; i < cells.Length; i++)
        {
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(raw[(i * sizeof(uint))..]);
            seen |= flags;
            cells[i] = (byte)flags;
        }

        return seen;
    }

    private sealed class MapAttributeSet : IMapAttributeSet
    {
        internal const int SECTREE_SIZE = 6400; // 64m x 64m

        internal const int
            CELL_SIZE = 50; // 50cm x 50cm  - basically a quarter of the size of a full world cell (2m x 2m)

        internal const int CELLS_PER_AXIS = SECTREE_SIZE / CELL_SIZE;
        internal const int CELLS_PER_SECTREE = CELLS_PER_AXIS * CELLS_PER_AXIS;

#pragma warning disable CA1814 // no multi dimensional arrays - is okay we want a grid here
        private readonly MapAttributeSectree?[,] _sectreesAttrs;
#pragma warning restore CA1814
        private readonly int _sectreesWidth;
        private readonly int _sectreesHeight;
        private readonly Coordinates _baseCoords;

        public MapAttributeSet(int sectreesWidth, int sectreesHeight, Coordinates basePosition,
#pragma warning disable CA1814 // no multi dimensional arrays - is okay we want a grid here
            MapAttributeSectree?[,] sectreesAttrs)
#pragma warning restore CA1814
        {
            _sectreesWidth = sectreesWidth;
            _sectreesHeight = sectreesHeight;
            _baseCoords = basePosition;
            _sectreesAttrs = sectreesAttrs;
        }

        public EMapAttributes GetAttributesAt(Coordinates coords)
        {
            if (!TryLocate(coords, out var locatedSectreeAttrs, out var cellX, out var cellY) ||
                locatedSectreeAttrs is null)
            {
                return EMapAttributes.NONE;
            }

            return locatedSectreeAttrs.Get(cellX, cellY);
        }

        private bool TryLocate(Coordinates coords, out MapAttributeSectree? sectreeAttrs, out int cellX, out int cellY)
        {
            sectreeAttrs = null;
            cellX = 0;
            cellY = 0;

            var relativeCoords = coords - _baseCoords;

            // find which sectree covers the x y relative map coords
            var sectreeIndexX = relativeCoords.X / SECTREE_SIZE;
            var sectreeIndexY = relativeCoords.Y / SECTREE_SIZE;
            if (sectreeIndexX >= _sectreesWidth || sectreeIndexY >= _sectreesHeight)
            {
                return false;
            }

            sectreeAttrs = _sectreesAttrs[sectreeIndexY, sectreeIndexX];

            // find which cell of the sectree covers the x y relative map coords
            cellX = (int)((relativeCoords.X % SECTREE_SIZE) / CELL_SIZE);
            cellY = (int)((relativeCoords.Y % SECTREE_SIZE) / CELL_SIZE);

            return cellX < CELLS_PER_AXIS && cellY < CELLS_PER_AXIS;
        }
    }

    /// <summary>A byte for each cell, not the enum's four: a realm has some 60 million cells</summary>
    private sealed class MapAttributeSectree(byte[] values)
    {
        public EMapAttributes Get(int x, int y)
        {
            return (EMapAttributes)values[y * MapAttributeSet.CELLS_PER_AXIS + x];
        }
    }
}