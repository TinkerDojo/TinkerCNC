using System.Text;
using TinkerCNC.GCode;
using TinkerCNC.Jobs;
using TinkerCNC.Localization;
using TinkerCNC.Motion;

namespace TinkerCNC.Tests;

public class ProgramRestartTests
{
    private const string Program = """
        ;@MKR|TIME|value=100
        G21 G90 G17 G54
        M7
        M6 T1
        M3 S12000
        G0 X0 Y0 Z5
        G1 Z-1 F600
        G1 X10
        M5
        M6 T2
        M4 S8000
        G55
        G1 Z-2 F300
        G1 X20
        M9
        M6 T3
        G0 Z5
        G1 X0 F800
        M30
        """;

    private static readonly GCodeAnalysis Analysis = GCodeEstimator.Analyze(Program);

    [Fact]
    public void Each_operation_knows_the_modal_state_the_program_was_in_when_it_began()
    {
        Assert.Equal(3, Analysis.Segments.Count);
        var second = Analysis.Segments[1].ModalAtStart;
        Assert.Equal((1.0, true, 17, 54, 600.0, 1, (int?)null, 12000.0, true, false),
            (second.UnitScale, second.Absolute, second.Plane, second.WorkOffset, second.FeedMmPerMin, second.MotionCode, second.Spindle,
                second.SpindleSpeed, second.Mist, second.Flood));
        var third = Analysis.Segments[2].ModalAtStart;
        Assert.Equal((55, 300.0, 4, 8000.0, false), (third.WorkOffset, third.FeedMmPerMin, third.Spindle, third.SpindleSpeed, third.Mist));
    }

    [Fact]
    public void The_trimmed_copy_restates_the_modal_state_and_keeps_the_lines_from_the_tool_change()
    {
        var restart = ProgramRestart.From(Analysis, "part.nc", Analysis.Segments[2]);

        Assert.Equal("part_from_T3.nc", restart.FileName);
        Assert.Equal("part.nc from T3", restart.Description.ToString());
        var lines = Encoding.UTF8.GetString(restart.Content).TrimEnd('\n').Split('\n');
        Assert.Equal("; TinkerCNC: part.nc from T3 (line 16 of 19)", lines[0]);
        Assert.Equal(["G21", "G90", "G17", "G55", "M4 S8000", "G1 F300", "M6 T3", "G0 Z5", "G1 X0 F800", "M30"], lines[1..]);
    }

    [Fact]
    public void A_spindle_that_is_off_and_inches_are_restated_as_such()
    {
        var analysis = GCodeEstimator.Analyze("G20 G91\nM6 T1\nG1 X1 F10\nG0 X0\nM5\nM6 T2\nG1 X2");
        var lines = Encoding.UTF8.GetString(ProgramRestart.From(analysis, "a.gcode", analysis.Segments[1]).Content).Split('\n');
        Assert.Equal(["G20", "G91", "G17", "G54", "G1 F10", "G0"], lines[1..7]); // the feed in the program's own unit, the motion mode in force
        Assert.Equal("a_from_T2.gcode", ProgramRestart.NameFor("a.gcode", analysis.Segments[1]));
    }

    [Fact]
    public void The_feed_is_never_restated_on_a_rapid_move_so_the_rapids_keep_their_speed()
    {
        var analysis = GCodeEstimator.Analyze("M6 T1\nG1 Z-1 F300\nG0 Z12\nM6 T4\nG0 X48 Y63\nG1 Z-2 F600");
        var lines = Encoding.UTF8.GetString(ProgramRestart.From(analysis, "a.nc", analysis.Segments[1]).Content).Split('\n');

        Assert.DoesNotContain(lines, l => l.StartsWith("G0", StringComparison.Ordinal) && l.Contains('F'));
        Assert.Equal(["G1 F300", "G0", "M6 T4"], lines[5..8]);
    }

    [Fact]
    public void A_dwell_does_not_change_the_spindle_speed()
    {
        var analysis = GCodeEstimator.Analyze("M3 S5000\nG4 S2\nM6 T1\nG1 X1 F100\nM6 T2\nG1 X2");
        Assert.Equal(5000, analysis.Segments[1].ModalAtStart.SpindleSpeed);
    }
}

public class WaitForGoPlanTests
{
    private static readonly MachineTravel CompactTravel = new(
        new AxisRange(-207, 0), new AxisRange(-206, 0), new AxisRange(-102, 0), -190.3, -194.114, -3);

    [Fact]
    public void A_queued_start_holds_first_and_lifts_the_head_before_everything_else_that_is_buffered()
    {
        var context = new JobStartContext(CompactTravel, new ToolpathBounds(0, 0, -1, 10, 10, 1), null, 1, [], ProgramSelectsTool: false);
        var plan = JobStartPlan.Create(new JobStartOptions { ZProbe = true }, context, "/sd/gcodes/a.nc", waitForGo: true);

        Assert.True(plan.HoldFirst);
        Assert.Equal("G54", plan.Commands[0]); // the program's work offset, sent at once
        Assert.Equal(["buffer G21", "buffer G53 G0 Z-4", "buffer G53 G0 Z-3"], plan.Commands.Skip(1).Take(3));
        Assert.Equal("buffer M370", plan.Commands[4]);
        Assert.StartsWith("buffer M495", plan.Commands[5]);
        Assert.Equal("play /sd/gcodes/a.nc", plan.Commands[^1]);
    }

    [Fact]
    public void A_start_by_hand_has_no_gate_and_both_share_the_measured_preparation()
    {
        var context = new JobStartContext(CompactTravel, new ToolpathBounds(0, 0, -1, 10, 10, 1), null, 1, [], ProgramSelectsTool: false);
        var options = new JobStartOptions { ZProbe = true };
        var byHand = JobStartPlan.Create(options, context, "/sd/gcodes/a.nc");
        var queued = JobStartPlan.Create(options, context, "/sd/gcodes/a.nc", waitForGo: true);

        Assert.False(byHand.HoldFirst);
        Assert.DoesNotContain(byHand.Commands, c => c.Contains("G53"));
        Assert.Equal(byHand.Preparation!.Fingerprint, queued.Preparation!.Fingerprint);
    }

    [Fact]
    public void The_gate_lifts_to_two_heights_so_one_of_them_always_moves()
    {
        var lifts = JobGate.Commands(CompactTravel).Where(c => c.StartsWith("G53")).ToList();

        Assert.Equal(2, lifts.Distinct().Count());
        Assert.True(JobGate.IsHeld(StatusReport.Parse("<Hold|MPos:0,0,0,0|WPos:0,0,0,0>")));
        Assert.False(JobGate.IsHeld(StatusReport.Parse("<Pause|MPos:0,0,0,0|WPos:0,0,0,0>")));
    }
}

public class ProgramResumeTests
{
    private const string Program = """
        G21 G90 G17 G54
        M6 T2
        M3 S12000
        M7
        G0 X0 Y0 Z5
        G1 Z-1 F600
        G1 X10
        G1 Y10
        G2 X20 Y20 I5 J5 F400
        G1 X30
        M30
        """;

    private static readonly GCodeAnalysis Analysis = GCodeEstimator.Analyze(Program);

    private static string[] Resume(int line, double[]? workZero = null) =>
        Encoding.UTF8.GetString(ProgramResume.From(Analysis, "part.nc", line, new ResumeContext(-3, workZero)).Content)
            .TrimEnd('\n').Split('\n');

    [Fact]
    public void Brings_the_machine_back_to_where_the_line_starts_then_goes_on_from_it()
    {
        var lines = Resume(8, [-120.5, -80, -60.25]);
        Assert.Equal(
        [
            "; TinkerCNC: part.nc resumed at line 8 of 11",
            "G21", "G90", "G17", "G54",
            "G10 L2 P0 X-120.5 Y-80", // X and Y only: a Z word would make the machine forget the tool's length
            "M6 T2",
            "G53 G0 Z-3",
            "G0 X10 Y0",          // where line 7 ended
            "M3 S12000", "G4 P4", // four seconds for the spindle to come up: the machine reads P as seconds
            "M7",
            "G1 Z-1 F600",        // down at the feed in force
            "G21", "G90", "G1 F600",
            "G1 Y10", "G2 X20 Y20 I5 J5 F400", "G1 X30", "M30",
        ], lines);
    }

    [Fact]
    public void Keeps_the_work_origin_when_it_is_not_known() =>
        Assert.DoesNotContain(Resume(8), l => l.StartsWith("G10", StringComparison.Ordinal));

    [Theory]
    [InlineData(-60.25, true)]
    [InlineData(-60.255, true)]     // the status report's rounding
    [InlineData(-48.1, false)]      // set anew, or the work offset of another program
    public void Resumes_only_on_the_z_zero_the_job_stopped_with(double machineZ, bool resumes)
    {
        var context = new ResumeContext(-3, [-120.5, -80, -60.25], MachineWorkZero: [-120.5, -80, machineZ]);

        if (resumes) Assert.NotEmpty(ProgramResume.From(Analysis, "part.nc", 8, context).Content);
        else Assert.Throws<LocalizedException>(() => ProgramResume.From(Analysis, "part.nc", 8, context));
    }

    [Theory]
    [InlineData(2, 12.345, true)]
    [InlineData(2, 12.346, true)]   // the status report's rounding
    [InlineData(2, 12.445, false)]  // the same tool, another length: every height would be 0.1 mm off
    [InlineData(1, 10.9, true)]     // another tool in the spindle: M6 T2 changes to the job's tool and measures it
    public void Resumes_only_with_the_tool_length_the_job_stopped_with(int toolNow, double offsetNow, bool resumes)
    {
        // Line 8 cuts with T2.
        var context = new ResumeContext(-3, [-120.5, -80, -60.25], MachineWorkZero: [-120.5, -80, -60.25],
            ToolThen: new ToolLength(2, 12.345), ToolNow: new ToolLength(toolNow, offsetNow));

        if (resumes) Assert.NotEmpty(ProgramResume.From(Analysis, "part.nc", 8, context).Content);
        else Assert.Throws<LocalizedException>(() => ProgramResume.From(Analysis, "part.nc", 8, context));
    }

    [Fact]
    public void Measuring_the_tool_again_comes_right_after_its_tool_change_and_replaces_the_length_check()
    {
        // The same tool, 0.1 mm longer than when the job stopped: measured anew instead of refused.
        var context = new ResumeContext(-3, [-120.5, -80, -60.25], MachineWorkZero: [-120.5, -80, -60.25],
            ToolThen: new ToolLength(2, 12.345), ToolNow: new ToolLength(2, 12.445), MeasureTool: true);

        var resume = ProgramResume.From(Analysis, "part.nc", 8, context);

        var lines = Encoding.UTF8.GetString(resume.Content).Split('\n');
        var measured = Array.IndexOf(lines, "M491");
        Assert.Equal("M6 T2", lines[measured - 1]);
        Assert.StartsWith("G53 G0 Z", lines[measured + 1]);
        Assert.Equal(measured + 2, resume.ToolMeasuredByLine); // the line after it, 1-based
    }

    [Theory]
    [InlineData("G21 G90\nG0 X0 Y0 Z5\nG1 Z-1 F600\nG1 X10", 4)]           // no tool named before the line
    [InlineData("G21 G90\nM6 T0\nG0 X0 Y0 Z5\nG1 Z-1 F600\nG1 X10", 5)]  // the probe: measured as the reference instead
    public void Only_a_cutting_tool_the_program_names_is_measured_again(string program, int line)
    {
        var resume = ProgramResume.From(GCodeEstimator.Analyze(program), "a.nc", line, new ResumeContext(-3, null, MeasureTool: true));

        Assert.DoesNotContain("M491", Encoding.UTF8.GetString(resume.Content).Split('\n'));
        Assert.Null(resume.ToolMeasuredByLine);
    }

    [Fact]
    public void A_snapshot_without_the_tool_length_resumes_as_before() =>
        Assert.NotEmpty(ProgramResume.From(Analysis, "part.nc", 8,
            new ResumeContext(-3, [-120.5, -80, -60.25], ToolNow: new ToolLength(2, 12.445))).Content);

    [Fact]
    public void After_a_tool_change_the_tool_stays_at_the_clearance_height()
    {
        // The machine ends a tool change at the clearance height: the program's last height (Z-1) is not where the new tool is.
        var analysis = GCodeEstimator.Analyze("G21 G90\nM6 T1\nG0 X10 Y10 Z5\nG1 Z-1 F300\nG1 X20\nM6 T2\nG0 X50 Y50\nG0 Z5\nG1 Z-1");
        var lines = Encoding.UTF8.GetString(ProgramResume.From(analysis, "a.nc", 7, new ResumeContext(-3, null)).Content).Split('\n');

        Assert.Equal(['Z'], analysis.StateBefore(7).UnknownAxes);
        Assert.Empty(analysis.StateBefore(9).UnknownAxes);
        Assert.Contains("G0 X20 Y10", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("G1 Z", StringComparison.Ordinal) && Array.IndexOf(lines, l) < Array.IndexOf(lines, "G0 X50 Y50"));
    }

    [Fact]
    public void After_the_way_to_the_parking_position_nothing_is_known_until_the_program_names_it()
    {
        var analysis = GCodeEstimator.Analyze("G21 G90\nG0 X10 Y10 Z5\nG1 Z-1 F300\nG28\nG0 X50 Y50\nG0 Z5\nG1 Z-1");

        Assert.Equal(['X', 'Y', 'Z'], analysis.StateBefore(5).UnknownAxes.Order());
        Assert.Equal(['Z'], analysis.StateBefore(6).UnknownAxes);
        Assert.Empty(analysis.StateBefore(7).UnknownAxes);
        Assert.Throws<LocalizedException>(() => ProgramResume.From(analysis, "a.nc", 5, new ResumeContext(-3, null)));
    }

    [Fact]
    public void An_arc_resumes_from_its_start_point()
    {
        var lines = Resume(9);
        Assert.Contains("G0 X10 Y10", lines);
        Assert.Equal("G2 X20 Y20 I5 J5 F400", lines[lines.Length - 3]);
        Assert.Equal("part_resume_L9.nc", ProgramResume.From(Analysis, "part.nc", 9, new ResumeContext(-3, null)).FileName);
    }

    [Fact]
    public void Approaches_in_millimetres_and_absolute_then_restores_inches_and_incremental_moves()
    {
        var inches = GCodeEstimator.Analyze("G20 G91\nM3 S8000\nG1 X1 Y1 F10\nG1 X1\nG1 Y1\n");
        var text = Encoding.UTF8.GetString(ProgramResume.From(inches, "inch.nc", 5, new ResumeContext(-3, null)).Content);
        var lines = text.TrimEnd('\n').Split('\n');
        Assert.Contains("G0 X50.8 Y25.4", lines);                 // 2 in, 1 in, absolute
        Assert.Contains("G1 Z0 F254", lines);                     // 10 in/min
        var restore = Array.IndexOf(lines, "G20");
        Assert.True(restore > Array.IndexOf(lines, "G1 Z0 F254"));
        Assert.Equal(["G20", "G91", "G1 F10", "G1 Y1"], lines[restore..]);
    }

    [Fact]
    public void After_a_retract_in_machine_coordinates_the_tool_stays_at_the_clearance_height()
    {
        var analysis = GCodeEstimator.Analyze("G21 G90\nM3 S10000\nG0 X10 Y10 Z5\nG1 Z-2 F300\nG1 X20 F900\nG53 G0 Z0\nG0 X50 Y50\nG1 Z-2 F300\nM30");
        var lines = Encoding.UTF8.GetString(ProgramResume.From(analysis, "a.nc", 7, new ResumeContext(-3, null)).Content).Split('\n');

        Assert.Contains("G0 X20 Y10", lines);                     // X and Y are known
        Assert.DoesNotContain(lines, l => l.StartsWith("G1 Z", StringComparison.Ordinal) && Array.IndexOf(lines, l) < Array.IndexOf(lines, "G0 X50 Y50"));
        Assert.Equal(['Z'], analysis.StateBefore(7).UnknownAxes);
        Assert.Empty(analysis.StateBefore(9).UnknownAxes);           // G1 Z-2 (absolute) made Z known again
    }

    [Fact]
    public void A_line_after_a_machine_coordinate_move_in_x_or_y_can_not_be_resumed()
    {
        var analysis = GCodeEstimator.Analyze("G21 G90\nG0 X10 Y10 Z5\nG53 G0 X0 Y0\nG1 Z-1 F300\nG1 X5");

        Assert.Throws<LocalizedException>(() => ProgramResume.From(analysis, "a.nc", 4, new ResumeContext(-3, null)));
        Assert.Equal(0, analysis.Times.Seconds[2]);                    // the G53 move has no estimate
    }
}

public class GCodeModalTrackingTests
{
    [Fact]
    public void A_code_with_a_decimal_part_is_not_taken_for_the_whole_number_one()
    {
        var analysis = GCodeEstimator.Analyze("G90 G94 G91.1 G17 G21\nM6 T1\nG0 X10 Y10\nG1 Z-1 F300\nM6 T2\nG0 X20 Y20");
        var restart = Encoding.UTF8.GetString(ProgramRestart.From(analysis, "a.nc", analysis.Segments[1]).Content).Split('\n');

        Assert.True(analysis.Segments[1].ModalAtStart.Absolute);   // G91.1 sets how arc centres are given, not G91
        Assert.Contains("G90", restart);
        Assert.DoesNotContain("G91", restart);
        Assert.Equal(20, analysis.EndPositions[^1].X);
    }

    [Fact]
    public void A_feed_on_the_line_that_switches_units_is_in_those_units()
    {
        var inches = GCodeEstimator.Analyze("G21\nG20 G1 X1 F10\nM6 T2\nG1 X2");
        Assert.Equal(254, inches.Segments[^1].ModalAtStart.FeedMmPerMin, 6);

        var millimetres = GCodeEstimator.Analyze("G20\nG21 G1 X1 F300\nM6 T2\nG1 X2");
        Assert.Equal(300, millimetres.Segments[^1].ModalAtStart.FeedMmPerMin, 6);
    }

    [Fact]
    public void A_restart_names_the_tool_when_its_tool_change_does_not()
    {
        var analysis = GCodeEstimator.Analyze("T1\nM6\nG1 X1 F100\nT4\nM6\nG1 X2");
        var lines = Encoding.UTF8.GetString(ProgramRestart.From(analysis, "a.nc", analysis.Segments[^1]).Content).TrimEnd('\n').Split('\n');

        Assert.Equal(4, analysis.Segments[^1].ToolNumber);
        Assert.Equal(["T4", "M6", "G1 X2"], lines[^3..]);

        var sameLine = GCodeEstimator.Analyze("T1 M6\nG1 X1 F100\nT4 M6\nG1 X2");
        var copy = Encoding.UTF8.GetString(ProgramRestart.From(sameLine, "a.nc", sameLine.Segments[^1]).Content).Split('\n');
        Assert.DoesNotContain("T4", copy);                                // "T4 M6" names it already
    }

    [Fact]
    public void A_move_in_machine_coordinates_breaks_the_drawn_path()
    {
        var toolpath = GCodeEstimator.Analyze("G0 X10 Y10 Z5\nG1 Z-1 F300\nG53 G0 Z0\nG0 X50").Toolpath;

        Assert.Equal(ToolpathMove.Jump, toolpath.Moves[^1]);         // where the head was after G53 is unknown
        Assert.Equal(-1, toolpath.Positions[^1]);                   // its Z is the last known one
    }
}
