using CoffeeShop.Catalog.Features.Staff;

namespace CoffeeShop.Catalog.Tests;

public sealed class PinTests
{
    // Unit tests use few iterations; the default (600,000) is checked separately.
    private const int FastIterations = 1_000;
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("1234", true)]
    [InlineData("123456", true)]
    [InlineData("123", false)]
    [InlineData("1234567", false)]
    [InlineData("12a4", false)]
    [InlineData("١٢٣٤", false)]   // non-ASCII digits
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Pin_has_four_to_six_ascii_digits(string? pin, bool valid) =>
        Assert.Equal(valid, PinHasher.IsValidFormat(pin));

    [Fact]
    public void Hash_uses_pbkdf2_with_600000_iterations_and_a_16_byte_salt_by_default()
    {
        var (hash, salt, iterations) = PinHasher.Hash("4821");

        Assert.Equal(600_000, iterations);
        Assert.Equal(16, salt.Length);
        Assert.Equal(32, hash.Length);
        Assert.True(PinHasher.Verify("4821", hash, salt, iterations));
    }

    [Fact]
    public void Same_pin_gets_a_different_salt_and_hash()
    {
        var first = PinHasher.Hash("4821", FastIterations);
        var second = PinHasher.Hash("4821", FastIterations);

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public void Wrong_pin_does_not_verify()
    {
        var (hash, salt, iterations) = PinHasher.Hash("4821", FastIterations);

        Assert.False(PinHasher.Verify("4822", hash, salt, iterations));
        Assert.False(PinHasher.Verify("48210", hash, salt, iterations));
        Assert.False(PinHasher.Verify("", hash, salt, iterations));
    }

    [Fact]
    public void Right_pin_signs_in_and_resets_the_failure_count()
    {
        var staff = Staff("4821");

        Assert.Equal(PinCheck.Wrong, staff.CheckPin("0000", Now));
        Assert.Equal(PinCheck.Ok, staff.CheckPin("4821", Now));
        Assert.Equal(0, staff.FailedAttempts);
    }

    [Fact]
    public void Five_wrong_pins_lock_for_five_minutes_even_for_the_right_pin()
    {
        var staff = Staff("4821");

        for (var i = 1; i < StaffMember.MaxFailedAttempts; i++)
        {
            Assert.Equal(PinCheck.Wrong, staff.CheckPin("0000", Now));
        }

        Assert.Equal(PinCheck.Locked, staff.CheckPin("0000", Now));
        Assert.Equal(Now.AddMinutes(5), staff.LockedUntil);
        Assert.Equal(PinCheck.Locked, staff.CheckPin("4821", Now.AddMinutes(4)));
        Assert.Equal(PinCheck.Ok, staff.CheckPin("4821", Now.AddMinutes(5)));
        Assert.Null(staff.LockedUntil);
    }

    [Fact]
    public void After_a_lock_runs_out_the_count_starts_again()
    {
        var staff = Staff("4821");
        for (var i = 0; i < StaffMember.MaxFailedAttempts; i++)
        {
            staff.CheckPin("0000", Now);
        }

        Assert.Equal(PinCheck.Wrong, staff.CheckPin("0000", Now.AddMinutes(6)));
        Assert.Equal(1, staff.FailedAttempts);
    }

    [Fact]
    public void Pin_reset_lifts_the_lock()
    {
        var staff = Staff("4821");
        for (var i = 0; i < StaffMember.MaxFailedAttempts; i++)
        {
            staff.CheckPin("0000", Now);
        }

        staff.SetPin("1357", Now, FastIterations);

        Assert.Equal(PinCheck.Ok, staff.CheckPin("1357", Now));
    }

    private static StaffMember Staff(string pin)
    {
        var staff = new StaffMember(Guid.CreateVersion7()) { StoreId = Guid.CreateVersion7(), DisplayName = "Ana K.", Role = "Cashier" };
        staff.SetPin(pin, Now, FastIterations);
        return staff;
    }
}
