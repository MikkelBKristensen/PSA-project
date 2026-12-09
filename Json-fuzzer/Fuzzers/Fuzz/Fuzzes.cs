namespace Fuzzers.Fuzz;

public enum Fuzzes
{
    Delete,
    Replace,
    Insert,
    // Inverts all 16 bits of a UTF-16 code unit.
    Flip,
    // Flips one bit of a UTF-16 code unit.
    BitFlip,
}
