using SimpelTransport.CodeTest.Application.Dto;
using SimpelTransport.CodeTest.Domain.ValueObjects;

namespace SimpelTransport.CodeTest.Application.Validators;

public class ShipmentValidator
{
    private const double SystemMaxWeight = 40000d;
    private const double SystemMaxDimension = 600d;

    public ValidationResultDto ValidateAndNormalize(ShipmentRequestDto request)
    {
        if (request.WeightKg <= 0 || request.LengthCm <= 0 || request.WidthCm <= 0 || request.HeightCm <= 0)
        {
            return new ValidationResultDto(false, request.DeclaredType, "Weight and dimensions must be strictly positive.");
        }

        if (request.WeightKg > SystemMaxWeight ||
            request.LengthCm > SystemMaxDimension ||
            request.WidthCm > SystemMaxDimension ||
            request.HeightCm > SystemMaxDimension)
        {
            return new ValidationResultDto(false, request.DeclaredType, "Shipment exceeds absolute system maximums.");
        }

        PackageType? bestFit = null;

        foreach (var type in PackageType.AllSorted)
        {
            if (type.CanFit(request.WeightKg, request.LengthCm, request.WidthCm, request.HeightCm))
            {
                bestFit = type;
                break;
            }
        }

        if (bestFit == null)
        {
            return new ValidationResultDto(false, request.DeclaredType, "Dimensions or weight do not fit any supported package type.");
        }

        return new ValidationResultDto(true, bestFit.Name, "Valid");
    }
}