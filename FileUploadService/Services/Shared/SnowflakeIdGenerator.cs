namespace FileUploadService.Services.Shared;

public sealed class SnowflakeIdGenerator
{
    // Custom epoch: 2024-01-01 UTC
    private static readonly long Epoch =
        new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private const int MachineIdBits = 10;
    private const int SequenceBits = 12;
    private const long MaxMachineId = (1L << MachineIdBits) - 1;   // 1023
    private const long MaxSequence = (1L << SequenceBits) - 1;      // 4095
    private const int TimestampShift = MachineIdBits + SequenceBits; // 22
    private const int MachineIdShift = SequenceBits;                 // 12

    private readonly long _machineId;
    private long _lastTimestamp = -1;
    private long _sequence = 0;
    private readonly object _lock = new();

    public SnowflakeIdGenerator(int machineId = 0)
    {
        if (machineId < 0 || machineId > MaxMachineId)
            throw new ArgumentOutOfRangeException(nameof(machineId), $"Must be 0–{MaxMachineId}.");

        _machineId = machineId;
    }

    public long NewId()
    {
        lock (_lock)
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Epoch;

            if (timestamp == _lastTimestamp)
            {
                _sequence = (_sequence + 1) & MaxSequence;
                if (_sequence == 0)
                {
                    // Sequence exhausted — spin until next millisecond.
                    while (timestamp <= _lastTimestamp)
                        timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Epoch;
                }
            }
            else
            {
                _sequence = 0;
            }

            _lastTimestamp = timestamp;

            return (timestamp << TimestampShift)
                 | (_machineId << MachineIdShift)
                 | _sequence;
        }
    }
}
