namespace AnimalDatabase.Api.Models;

public sealed class ImageLicenseBackfillStatus
{
    public string Status { get; set; } = "idle";
    public int Examined { get; set; }
    public int Filled { get; set; }
    public int AlreadyHadLicense { get; set; }
    public int NotWikimedia { get; set; }
    public int NotFound { get; set; }
    public int Failed { get; set; }
    public int NdExisting { get; set; }
    public int Remaining { get; set; }
}
