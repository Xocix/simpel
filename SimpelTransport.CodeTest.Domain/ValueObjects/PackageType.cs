namespace SimpelTransport.CodeTest.Domain.ValueObjects;

public record PackageType(string Name, double MaxWeightKg, double MaxFootprintSmallSideCm, double MaxFootprintLargeSideCm, double MaxHeightCm)
{
    public static readonly PackageType Package = new("Package", 35d, 150d, 150d, 150d);
    public static readonly PackageType HalfPallet = new("HalfPallet", 400d, 60d, 80d, double.MaxValue);
    public static readonly PackageType Pallet = new("Pallet", 1000d, 300d, 600d, double.MaxValue);

    public static readonly IReadOnlyList<PackageType> AllSorted = [Package, HalfPallet, Pallet];

    public bool CanFit(double weight, double length, double width, double height)
    {
        if (weight > MaxWeightKg || height > MaxHeightCm)
        {
            return false;
        }

        double footprintSmall = Math.Min(length, width);
        double footprintLarge = Math.Max(length, width);

        return footprintSmall <= MaxFootprintSmallSideCm &&
               footprintLarge <= MaxFootprintLargeSideCm;
    }
}

