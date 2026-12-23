using AwesomeAssertions;
using Pallasite.HeadlessClient;
using Xunit;

namespace HeadlessClient.Tests;

public class QuestPageTests
{
    [Fact]
    public void AQuestionOfTwoChoices_IsReadWithItsLinesAndButtons()
    {
        var page = QuestPage.Parse(1, "Go in?[ENTER]With A and B.[ENTER][QUESTION 1;Yes|2;No]");

        page.Lines.Should().Equal("Go in?", "With A and B.");
        page.Choices.Should().Equal("Yes", "No");
        (page.HasNext, page.HasInput, page.IsDone).Should().Be((false, false, false));
        page.Text.Should().NotContain("QUESTION");
    }

    [Fact]
    public void ANextAndADoneAreFlags_NotText()
    {
        QuestPage.Parse(0, "Well done.[ENTER][NEXT]").Should().Match<QuestPage>(p => p.HasNext && p.Lines.Count == 1 && p.Lines[0] == "Well done.");
        QuestPage.Parse(0, "[DONE]").Should().Match<QuestPage>(p => p.IsDone && p.Lines.Count == 0);
        QuestPage.Parse(0, "Name?[ENTER][INPUT]").HasInput.Should().BeTrue();
    }
}
