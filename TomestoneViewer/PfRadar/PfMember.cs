using Lumina.Excel.Sheets;
using TomestoneViewer.Character;

namespace TomestoneViewer.PfRadar;

internal class PfMember(ulong contentId, JobId jobId)
{
    public ulong ContentId { get; } = contentId;

    public JobId JobId { get; } = jobId;

    public string? Name { get; set; }

    public CharacterId? CharId { get; set; }

    public CharData? CharData { get; set; }

    public string? Note { get; set; }

    // null keeps game's own tooltip
    public string? Tooltip()
    {
        if (this.Name == null)
        {
            return null;
        }

        var job = Service.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(this.JobId.Id)?.Abbreviation.ToString();
        var world = this.CharId == null ? string.Empty : $"@{this.CharId.World}";
        return $"{this.Name}{world} ({job})";
    }
}
