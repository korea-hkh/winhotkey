using WinHotKey.Core;
using WinHotKey.Core.Config;
using Xunit;

namespace WinHotKey.Tests;

public sealed class HotkeyValidatorTests
{
    private static readonly Guid EditingId = Guid.NewGuid();

    [Theory]
    [InlineData(HotkeyModifier.None, 'A')]
    [InlineData(HotkeyModifier.None, '1')]
    [InlineData(HotkeyModifier.None, 0x20)] // Space
    [InlineData(HotkeyModifier.None, 0x0D)] // Enter
    [InlineData(HotkeyModifier.Shift, 'A')]
    [InlineData(HotkeyModifier.Shift, '5')]
    [InlineData(HotkeyModifier.Shift, 0xBA)] // OEM ;
    [InlineData(HotkeyModifier.Shift, 0x20)] // Shift+Space
    [InlineData(HotkeyModifier.Control, 'C')]
    [InlineData(HotkeyModifier.Control, 'V')]
    [InlineData(HotkeyModifier.Control, 'X')]
    [InlineData(HotkeyModifier.Control, 'Z')]
    [InlineData(HotkeyModifier.Control, 'Y')]
    [InlineData(HotkeyModifier.Control, 'A')]
    [InlineData(HotkeyModifier.Control, 'S')]
    [InlineData(HotkeyModifier.Control, 'F')]
    [InlineData(HotkeyModifier.Control, 'P')]
    [InlineData(HotkeyModifier.Control, 'W')]
    [InlineData(HotkeyModifier.Control, 'T')]
    [InlineData(HotkeyModifier.Control, 0x1B)] // Ctrl+Esc
    [InlineData(HotkeyModifier.Alt, 0x73)] // Alt+F4
    [InlineData(HotkeyModifier.Alt, 0x09)] // Alt+Tab
    [InlineData(HotkeyModifier.Alt, 0x1B)] // Alt+Esc
    [InlineData(HotkeyModifier.Alt, 0x20)] // Alt+Space
    public void Validate_ReturnsBlocked_ForForbiddenCombinations(HotkeyModifier mods, int vk)
    {
        var result = HotkeyValidator.Validate(new KeyCombination(mods, vk), [], EditingId);
        Assert.Equal(ValidationOutcome.Blocked, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Theory]
    [InlineData(HotkeyModifier.None, 0x70)] // F1
    [InlineData(HotkeyModifier.None, 0x71)] // F2
    [InlineData(HotkeyModifier.None, 0x74)] // F5
    [InlineData(HotkeyModifier.None, 0x7B)] // F12
    [InlineData(HotkeyModifier.Shift, 0x74)] // Shift+F5
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, 'T')]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, 'N')]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, 0x1B)] // Ctrl+Shift+Esc
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, '1')]
    [InlineData(HotkeyModifier.Alt, '1')]
    [InlineData(HotkeyModifier.Alt, '9')]
    public void Validate_ReturnsWarning_ForKnownAppConflicts(HotkeyModifier mods, int vk)
    {
        var result = HotkeyValidator.Validate(new KeyCombination(mods, vk), [], EditingId);
        Assert.Equal(ValidationOutcome.Warning, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Theory]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Alt, '1')]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Alt, 'D')]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, 'D')]
    [InlineData(HotkeyModifier.Alt, 'D')]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Alt | HotkeyModifier.Shift, 0x70)]
    public void Validate_ReturnsOk_ForRecommendedCombinations(HotkeyModifier mods, int vk)
    {
        var result = HotkeyValidator.Validate(new KeyCombination(mods, vk), [], EditingId);
        Assert.Equal(ValidationOutcome.Ok, result.Outcome);
    }

    [Fact]
    public void Validate_ReturnsUnchanged_WhenSameKeyOnSameItem()
    {
        var item = new HotkeyItemModel { Id = EditingId, Name = "프로젝트" };
        var combo = new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1');
        item.SetKeyCombination(combo);

        var result = HotkeyValidator.Validate(combo, [item], EditingId);
        Assert.Equal(ValidationOutcome.Unchanged, result.Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_ReturnsDuplicate_AgainstActiveOrDisabledOtherItem(bool otherEnabled)
    {
        var otherId = Guid.NewGuid();
        var other = new HotkeyItemModel { Id = otherId, Name = "다운로드", Enabled = otherEnabled };
        var combo = new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '2');
        other.SetKeyCombination(combo);

        var result = HotkeyValidator.Validate(combo, [other], EditingId);
        Assert.Equal(ValidationOutcome.Duplicate, result.Outcome);
        Assert.Equal(otherId, result.ConflictItemId);
        Assert.Equal("다운로드", result.ConflictItemName);
    }
}
