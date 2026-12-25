using OkScript.Application.Conditions;
using OkScript.Application.Vision;
using OkScript.Application.Workflows;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class ConditionEvaluatorTests
{
    private static WorkflowExecutionContext Context(Action<WorkflowVariableStore>? seed = null, CancellationToken ct = default)
    {
        var store = new WorkflowVariableStore();
        seed?.Invoke(store);
        return new WorkflowContextFactory().Create("exec-1", "emulator-5554", store, ct);
    }

    private static ConditionDefinition Comparison(ConditionOperator op, ConditionOperand left, ConditionOperand right) =>
        new("comparison", op, left, right);

    [Fact]
    public async Task NumericEquality_ComparesAsNumber()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = Comparison(ConditionOperator.Equals, ConditionOperand.FromVariable("count"), ConditionOperand.FromLiteral("5"));

        var result = await registry.EvaluateAsync(condition, Context(s => s.SetValue("count", 5)), CancellationToken.None);

        Assert.True(result.IsSatisfied);
        Assert.Equal("5", result.ActualValue);
    }

    [Fact]
    public async Task TextEquality_IsCaseInsensitive()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = Comparison(ConditionOperator.Equals, ConditionOperand.FromVariable("state"), ConditionOperand.FromLiteral("RUNNING"));

        var result = await registry.EvaluateAsync(condition, Context(s => s.SetValue("state", "running")), CancellationToken.None);

        Assert.True(result.IsSatisfied);
    }

    [Fact]
    public async Task TextOperators_ContainsStartsWithEndsWith_AreCaseInsensitive()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var context = Context(s => s.SetValue("text", "Bonjour le Monde"));
        foreach (var op in new[] { ConditionOperator.Contains, ConditionOperator.StartsWith, ConditionOperator.EndsWith })
        {
            var literal = op switch
            {
                ConditionOperator.Contains => "LE MONDE",
                ConditionOperator.StartsWith => "bonjour",
                _ => "MONDE"
            };
            var result = await registry.EvaluateAsync(
                Comparison(op, ConditionOperand.FromVariable("text"), ConditionOperand.FromLiteral(literal)),
                context, CancellationToken.None);
            Assert.True(result.IsSatisfied, $"Operator {op} should match.");
        }
    }

    [Fact]
    public async Task MissingVariable_ThrowsExplicitError()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = Comparison(ConditionOperator.Equals, ConditionOperand.FromVariable("missing"), ConditionOperand.FromLiteral("1"));

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(), CancellationToken.None));

        Assert.Equal("VARIABLE_NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task IncompatibleType_ForOrderingComparison_ThrowsExplicitError()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = Comparison(ConditionOperator.GreaterThan, ConditionOperand.FromVariable("text"), ConditionOperand.FromLiteral("3"));

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(s => s.SetValue("text", "abc")), CancellationToken.None));

        Assert.Equal("TYPE_INCOMPATIBLE", ex.Code);
    }

    [Fact]
    public async Task UnknownOperator_IsRejected()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = Comparison((ConditionOperator)999, ConditionOperand.FromLiteral("1"), ConditionOperand.FromLiteral("1"));

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(), CancellationToken.None));

        Assert.Equal("UNKNOWN_OPERATOR", ex.Code);
    }

    [Fact]
    public async Task UnknownEvaluator_IsRejected()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = new ConditionDefinition("does-not-exist");

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(), CancellationToken.None));

        Assert.Equal("UNKNOWN_EVALUATOR", ex.Code);
    }

    [Fact]
    public async Task VariableCondition_ParsesBooleanAndNumericValues()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = new ConditionDefinition("variable", Left: ConditionOperand.FromVariable("flag"));

        var trueResult = await registry.EvaluateAsync(condition, Context(s => s.SetValue("flag", "true")), CancellationToken.None);
        var falseResult = await registry.EvaluateAsync(condition, Context(s => s.SetValue("flag", 0)), CancellationToken.None);

        Assert.True(trueResult.IsSatisfied);
        Assert.False(falseResult.IsSatisfied);
    }

    [Fact]
    public async Task Cancellation_IsPropagated()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var condition = new ConditionDefinition("variable", Left: ConditionOperand.FromLiteral("true"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            registry.EvaluateAsync(condition, Context(ct: cts.Token), cts.Token));
    }

    [Fact]
    public async Task Timeout_IsReportedExplicitly()
    {
        var registry = new ConditionEvaluatorRegistry([new SlowEvaluator()]);
        var condition = new ConditionDefinition("slow", TimeoutMilliseconds: 30);

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(), CancellationToken.None));

        Assert.Equal("TIMEOUT", ex.Code);
    }

    [Fact]
    public async Task YoloCondition_IsTrueAboveThreshold_AndFalseBelow()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var observation = new VisionAnalysisResult("C:\\img.png", 100, 100, null,
            [new VisionDetection("button", 0.82, 1, 1, 20, 20), new VisionDetection("other", 0.4, 1, 1, 20, 20)], []);
        var context = Context(s => s.SetValue("vision_result", observation));
        var above = new ConditionDefinition("yolo", TargetClass: "button", Threshold: 0.7);
        var below = new ConditionDefinition("yolo", TargetClass: "button", Threshold: 0.9);

        var ok = await registry.EvaluateAsync(above, context, CancellationToken.None);
        var ko = await registry.EvaluateAsync(below, context, CancellationToken.None);

        Assert.True(ok.IsSatisfied);
        Assert.Equal("0.82", ok.ActualValue);
        Assert.False(ko.IsSatisfied);
    }

    [Fact]
    public async Task YoloCondition_WithoutObservation_IsFalse()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = new ConditionDefinition("yolo", TargetClass: "button", Threshold: 0.5);

        var result = await registry.EvaluateAsync(condition, Context(), CancellationToken.None);

        Assert.False(result.IsSatisfied);
    }

    [Fact]
    public async Task YoloCondition_RejectsInvalidThreshold()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var condition = new ConditionDefinition("yolo", TargetClass: "button", Threshold: 1.5);

        var ex = await Assert.ThrowsAsync<ConditionEvaluationException>(() =>
            registry.EvaluateAsync(condition, Context(), CancellationToken.None));

        Assert.Equal("INVALID_CONDITION", ex.Code);
    }

    [Fact]
    public async Task OcrCondition_DetectsPresentAndAbsentText()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var present = Context(s => s.SetValue("vision_result",
            new VisionAnalysisResult("C:\\img.png", 100, 100, "Etat OK valide", [], [])));
        var absent = Context(s => s.SetValue("vision_result",
            new VisionAnalysisResult("C:\\img.png", 100, 100, "Erreur reseau", [], [])));
        var condition = new ConditionDefinition("ocr", ConditionOperator.Contains, ExpectedText: "ok");

        var yes = await registry.EvaluateAsync(condition, present, CancellationToken.None);
        var no = await registry.EvaluateAsync(condition, absent, CancellationToken.None);

        Assert.True(yes.IsSatisfied);
        Assert.False(no.IsSatisfied);
    }

    [Fact]
    public async Task OcrCondition_WithEmptyText_IsFalseForContains()
    {
        var registry = ConditionEvaluatorRegistry.CreateDefault();
        var context = Context(s => s.SetValue("vision_result",
            new VisionAnalysisResult("C:\\img.png", 100, 100, null, [], [])));
        var condition = new ConditionDefinition("ocr", ConditionOperator.Contains, ExpectedText: "ok");

        var result = await registry.EvaluateAsync(condition, context, CancellationToken.None);

        Assert.False(result.IsSatisfied);
        Assert.Equal(string.Empty, result.ActualValue);
    }

    private sealed class SlowEvaluator : IConditionEvaluator
    {
        public string EvaluatorType => "slow";
        public async Task<ConditionResult> EvaluateAsync(ConditionDefinition condition, WorkflowExecutionContext context, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new ConditionResult(true, EvaluatorType, null, null);
        }
    }
}
