using AbilityKit.Dataflow;
using Xunit;

namespace AbilityKit.Dataflow.Tests;

public sealed class DataflowPipelineTests
{
    [Fact]
    public void Default_result_has_no_failed_stage()
    {
        var result = default(DataflowResult<int>);

        Assert.True(result.IsSuccess);
        Assert.False(result.HasError);
        Assert.Equal(0, result.ProcessedCount);
        Assert.Equal(-1, result.FailedProcessorIndex);
        Assert.Null(result.FailedProcessorName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Result_without_error_does_not_report_supplied_failure_metadata(bool aborted)
    {
        var result = new DataflowResult<int>(7, 1, aborted, failedProcessorIndex: 0, failedProcessorName: "Stale");

        Assert.Equal(aborted, result.IsAborted);
        Assert.False(result.HasError);
        Assert.Equal(7, result.Output);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(-1, result.FailedProcessorIndex);
        Assert.Null(result.FailedProcessorName);
    }

    [Fact]
    public void Execute_feeds_compatible_output_into_the_next_processor()
    {
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new DelegateProcessor<int, int>("Increment", (value, _) => value + 1))
            .AddProcessor(new DelegateProcessor<int, int>("Double", (value, _) => value * 2));

        var result = pipeline.Execute(3, new DataflowContext());

        Assert.True(result.IsSuccess);
        Assert.Equal(8, result.Output);
        Assert.Equal(2, result.ProcessedCount);
    }

    [Fact]
    public void Execute_keeps_original_input_for_incompatible_output_types()
    {
        var observedInput = string.Empty;
        var pipeline = new DataflowPipeline<string, int>()
            .AddProcessor(new DelegateProcessor<string, int>("Length", (value, _) => value.Length))
            .AddProcessor(new DelegateProcessor<string, int>("Observe", (value, _) =>
            {
                observedInput = value;
                return value[0];
            }));

        var result = pipeline.Execute("abc", new DataflowContext());

        Assert.Equal("abc", observedInput);
        Assert.Equal((int)'a', result.Output);
        Assert.Equal(2, result.ProcessedCount);
    }

    [Fact]
    public void Execute_reports_abort_after_last_processor_and_preserves_output()
    {
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new DelegateProcessor<int, int>("Stop", (value, context) =>
            {
                context.Abort();
                return value + 4;
            }));

        var result = pipeline.Execute(3, new DataflowContext());

        Assert.True(result.IsAborted);
        Assert.False(result.IsSuccess);
        Assert.Equal(7, result.Output);
        Assert.Equal(1, result.ProcessedCount);
    }

    [Fact]
    public void Execute_honors_pre_aborted_context_even_for_empty_pipeline()
    {
        var context = new DataflowContext();
        context.Abort();

        var result = new DataflowPipeline<int, int>().Execute(3, context);

        Assert.True(result.IsAborted);
        Assert.Equal(0, result.ProcessedCount);
    }

    [Fact]
    public void Execute_failure_preserves_partial_output_and_failed_stage_identity()
    {
        var error = new InvalidOperationException("failure");
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new DelegateProcessor<int, int>("Increment", (value, _) => value + 1))
            .AddProcessor(new DelegateProcessor<int, int>("Broken", (_, _) => throw error));

        var result = pipeline.Execute(1, new DataflowContext());

        Assert.True(result.HasError);
        Assert.Same(error, result.Error);
        Assert.Equal(2, result.Output);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(1, result.FailedProcessorIndex);
        Assert.Equal("Broken", result.FailedProcessorName);
    }

    [Fact]
    public void Execute_does_not_report_the_previous_name_when_the_current_name_throws()
    {
        var error = new InvalidOperationException("name unavailable");
        var broken = new BrokenNameProcessor(error);
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new DelegateProcessor<int, int>("Increment", (value, _) => value + 1))
            .AddProcessor(broken);

        var result = pipeline.Execute(1, new DataflowContext());

        Assert.Same(error, result.Error);
        Assert.Equal(2, result.Output);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(1, result.FailedProcessorIndex);
        Assert.Null(result.FailedProcessorName);
        Assert.False(broken.Processed);
    }

    private sealed class BrokenNameProcessor : IDataflowProcessor<int, int>
    {
        private readonly Exception _error;

        public BrokenNameProcessor(Exception error)
        {
            _error = error;
        }

        public string Name => throw _error;
        public bool Processed { get; private set; }

        public int Process(int input, IDataflowContext context)
        {
            Processed = true;
            return input;
        }
    }

    [Fact]
    public void Execute_uses_a_processor_snapshot()
    {
        var pipeline = new DataflowPipeline<int, int>();
        var appended = new DelegateProcessor<int, int>("Appended", (value, _) => value + 1);
        pipeline.AddProcessor(new DelegateProcessor<int, int>("Mutator", (value, _) =>
        {
            pipeline.AddProcessor(appended);
            return value + 1;
        }));
        pipeline.AddProcessor(new DelegateProcessor<int, int>("Existing", (value, _) => value + 1));

        var first = pipeline.Execute(0, new DataflowContext());
        var second = pipeline.Execute(0, new DataflowContext());

        Assert.Equal(2, first.Output);
        Assert.Equal(2, first.ProcessedCount);
        Assert.Equal(3, second.Output);
        Assert.Equal(3, second.ProcessedCount);
    }

    [Fact]
    public void Execute_reuses_unchanged_processor_snapshot_without_allocating()
    {
        var pipeline = new DataflowPipeline<string, string>()
            .AddProcessor(new DelegateProcessor<string, string>("Identity", (value, _) => value));
        var context = new DataflowContext();
        var result = pipeline.Execute("input", context);
        for (var iteration = 0; iteration < 32; iteration++)
        {
            result = pipeline.Execute("input", context);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var iteration = 0; iteration < 128; iteration++)
        {
            result = pipeline.Execute("input", context);
        }
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("input", result.Output);
        Assert.Equal(0L, allocatedBytes);
    }

    [Fact]
    public void Execute_nested_call_sees_new_configuration_without_changing_outer_snapshot()
    {
        var pipeline = new DataflowPipeline<int, int>();
        DataflowResult<int> nested = default;
        pipeline.AddProcessor(new DelegateProcessor<int, int>("Reconfigure", (value, _) =>
        {
            pipeline.Clear();
            pipeline.AddProcessor(new DelegateProcessor<int, int>("Replacement", (input, _) => input + 100));
            nested = pipeline.Execute(value, new DataflowContext());
            return value + 1;
        }));
        pipeline.AddProcessor(new DelegateProcessor<int, int>("Original", (value, _) => value * 2));

        var outer = pipeline.Execute(3, new DataflowContext());

        Assert.Equal(103, nested.Output);
        Assert.Equal(1, nested.ProcessedCount);
        Assert.Equal(8, outer.Output);
        Assert.Equal(2, outer.ProcessedCount);
    }

    [Fact]
    public void Execute_refreshes_snapshot_after_batch_add_insert_remove_and_clear()
    {
        var pipeline = new DataflowPipeline<int, int>();
        var context = new DataflowContext();
        var increment = new DelegateProcessor<int, int>("Increment", (value, _) => value + 1);
        var doubleValue = new DelegateProcessor<int, int>("Double", (value, _) => value * 2);
        pipeline.AddProcessor(increment);
        Assert.Equal(4, pipeline.Execute(3, context).Output);

        pipeline.AddProcessors(doubleValue, increment);
        Assert.Equal(9, pipeline.Execute(3, context).Output);

        pipeline.InsertProcessor(0, doubleValue);
        Assert.Equal(15, pipeline.Execute(3, context).Output);

        Assert.True(pipeline.RemoveProcessor(1));
        Assert.Equal(13, pipeline.Execute(3, context).Output);

        pipeline.Clear();
        Assert.Equal(0, pipeline.Execute(3, context).ProcessedCount);
    }

    [Fact]
    public void AddProcessors_validates_the_whole_batch_before_mutating_pipeline()
    {
        var pipeline = new DataflowPipeline<int, int>();
        var valid = new DelegateProcessor<int, int>("Valid", (value, _) => value);

        Assert.Throws<ArgumentNullException>(() => pipeline.AddProcessors(null!));
        Assert.Throws<ArgumentException>(() => pipeline.AddProcessors(valid, null!));
        Assert.True(pipeline.IsEmpty);
    }

    [Fact]
    public void Builder_returns_independent_pipeline_snapshots()
    {
        var builder = new DataflowPipelineBuilder<int, int>()
            .Add((value, _) => value + 1);
        var first = builder.Build();
        builder.Add((value, _) => value + 1);
        var second = builder.Build();

        first.Clear();

        Assert.True(first.IsEmpty);
        Assert.Equal(2, second.ProcessorCount);
        Assert.Equal(2, second.Execute(0, new DataflowContext()).Output);
    }

    [Fact]
    public void Clone_copies_structure_and_shares_processor_instances()
    {
        var processor = new DelegateProcessor<int, int>("Shared", (value, _) => value + 1);
        var original = new DataflowPipeline<int, int>().AddProcessor(processor);
        var clone = ((DataflowPipeline<int, int>)original).Clone();

        clone.Clear();

        Assert.Equal(1, original.ProcessorCount);
        Assert.Same(processor, original.GetProcessor(0));
        Assert.True(clone.IsEmpty);
    }

    [Fact]
    public void Composite_chains_compatible_outputs_and_copies_constructor_array()
    {
        var originalSecond = new DelegateProcessor<int, int>("Double", (value, _) => value * 2);
        IDataflowProcessor<int, int>[] processors =
        {
            new DelegateProcessor<int, int>("Increment", (value, _) => value + 1),
            originalSecond
        };
        var composite = new CompositeProcessor<int, int>(processors);
        processors[1] = new DelegateProcessor<int, int>("Replacement", (_, _) => -1);

        var output = composite.Process(3, new DataflowContext());

        Assert.Equal(8, output);
    }

    [Fact]
    public void Composite_rejects_null_batches_and_members()
    {
        var valid = new DelegateProcessor<int, int>("Valid", (value, _) => value);

        Assert.Throws<ArgumentNullException>(() => new CompositeProcessor<int, int>(null!));
        Assert.Throws<ArgumentException>(() => new CompositeProcessor<int, int>(valid, null!));
    }

    [Fact]
    public void Composite_stops_after_interrupt_but_keeps_the_current_output()
    {
        var laterCalls = 0;
        var composite = new CompositeProcessor<int, int>(
            new DelegateProcessor<int, int>("Increment", (value, _) => value + 1),
            new StopAndTransformProcessor(),
            new DelegateProcessor<int, int>("LaterChild", (value, _) => { laterCalls++; return value; }));
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(composite)
            .AddProcessor(new DelegateProcessor<int, int>("LaterStage", (value, _) => { laterCalls++; return value; }));

        var result = pipeline.Execute(3, new DataflowContext());

        Assert.True(result.IsAborted);
        Assert.Equal(8, result.Output);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(0, laterCalls);
    }

    [Fact]
    public void Composite_abort_then_throw_only_preserves_completed_top_level_output()
    {
        var error = new InvalidOperationException("child failed after aborting");
        var context = new DataflowContext();
        var laterCalls = 0;
        var later = new DelegateProcessor<int, int>("Later", (value, _) => { laterCalls++; return value; });
        var composite = new CompositeProcessor<int, int>(
            new DelegateProcessor<int, int>("ChildOutput", (value, _) => value * 2),
            new DelegateProcessor<int, int>("BrokenChild", (_, executionContext) =>
            {
                executionContext.Abort();
                throw error;
            }),
            later);
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new DelegateProcessor<int, int>("Completed", (value, _) => value + 1))
            .AddProcessor(composite)
            .AddProcessor(later);

        var result = pipeline.Execute(3, context);

        Assert.False(result.IsAborted);
        Assert.True(context.IsAborted);
        Assert.Same(error, result.Error);
        Assert.Equal(4, result.Output);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(1, result.FailedProcessorIndex);
        Assert.Equal(composite.Name, result.FailedProcessorName);
        Assert.Equal(0, laterCalls);
    }

    [Fact]
    public void Conditional_false_feeds_default_output_without_aborting()
    {
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new PositiveOnlyProcessor())
            .AddProcessor(new DelegateProcessor<int, int>("Increment", (value, _) => value + 1));

        var result = pipeline.Execute(-3, new DataflowContext());

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Output);
        Assert.Equal(2, result.ProcessedCount);
    }

    [Fact]
    public void Validator_failure_aborts_and_preserves_configured_output()
    {
        var pipeline = new DataflowPipeline<int, int>()
            .AddProcessor(new PositiveValidator());

        var result = pipeline.Execute(-3, new DataflowContext());

        Assert.True(result.IsAborted);
        Assert.Equal(-1, result.Output);
        Assert.Equal(1, result.ProcessedCount);
    }

    [Fact]
    public void Processor_base_rejects_null_context()
    {
        Assert.Throws<ArgumentNullException>(() => new IdentityProcessor().Process(1, null!));
    }

    private sealed class DelegateProcessor<TInput, TOutput> : IDataflowProcessor<TInput, TOutput>
    {
        private readonly Func<TInput, IDataflowContext, TOutput> _process;

        public DelegateProcessor(string name, Func<TInput, IDataflowContext, TOutput> process)
        {
            Name = name;
            _process = process;
        }

        public string Name { get; }

        public TOutput Process(TInput input, IDataflowContext context) => _process(input, context);
    }

    private sealed class IdentityProcessor : DataflowProcessor<int>
    {
    }

    private sealed class StopAndTransformProcessor : InterruptProcessor<int, int>
    {
        protected override bool ShouldInterrupt(int input, IDataflowContext context) => true;

        protected override int Transform(int input, IDataflowContext context) => context.IsAborted ? input * 2 : -1;
    }

    private sealed class PositiveOnlyProcessor : ConditionalProcessor<int, int>
    {
        protected override bool ShouldProcess(int input, IDataflowContext context) => input > 0;

        protected override int OnProcessWhenTrue(int input, IDataflowContext context) => input * 2;
    }

    private sealed class PositiveValidator : ValidatorProcessor<int>
    {
        protected override int DefaultOnFail => -1;

        protected override bool Validate(int input, IDataflowContext context) => input > 0;
    }
}
