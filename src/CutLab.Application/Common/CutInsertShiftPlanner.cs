namespace CutLab.Application.Common;

using CutLab.Domain.Common;
using CutLab.Domain.Scanning;
using CutLab.Domain.ValueObjects;

public sealed record InsertShiftPlan(
    CutNumber InsertCut,
    IReadOnlyDictionary<CutNumber, CutNumber> RenumberMap);

public static class CutInsertShiftPlanner
{
    public static Result<InsertShiftPlan> Build(
        ScanSession session,
        int episode,
        int scene,
        int afterCut)
    {
        if (afterCut < 1)
        {
            return Result.Failure<InsertShiftPlan>("插卡位置必须大于 0。");
        }

        var insertCut = new CutNumber(episode, scene, afterCut + 1);
        var mapping = new Dictionary<CutNumber, CutNumber>();

        var distinctCuts = session.GetRecognized()
            .Where(asset => asset.ParsedCut is { } cut
                            && cut.Episode == episode
                            && cut.Scene == scene)
            .Select(asset => asset.ParsedCut!.Value)
            .Distinct()
            .ToList();

        foreach (var parsedCut in distinctCuts)
        {
            if (parsedCut.Cut <= afterCut)
            {
                continue;
            }

            mapping[parsedCut] = new CutNumber(
                parsedCut.Episode,
                parsedCut.Scene,
                parsedCut.Cut + 1,
                parsedCut.InsertSuffix);
        }

        return Result.Success(new InsertShiftPlan(insertCut, mapping));
    }
}
