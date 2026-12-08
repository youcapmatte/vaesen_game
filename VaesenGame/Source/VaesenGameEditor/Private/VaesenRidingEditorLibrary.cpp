#include "VaesenRidingEditorLibrary.h"

#include "Animation/AnimSequence.h"
#include "Animation/BlendSpace.h"
#include "Animation/Skeleton.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "Misc/PackageName.h"
#include "UObject/Package.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenRidingEditor, Log, All);

UBlendSpace* UVaesenRidingEditorLibrary::CreateRidingBlendSpace(const FString& AssetPath, USkeleton* Skeleton, const TArray<UAnimSequence*>& Animations, const TArray<FVector2D>& Positions, float MinSpeed, float MaxSpeed)
{
	if (!Skeleton || Animations.Num() == 0 || Animations.Num() != Positions.Num())
	{
		UE_LOG(LogVaesenRidingEditor, Error, TEXT("CreateRidingBlendSpace %s: needs a skeleton and one position for each animation."), *AssetPath);
		return nullptr;
	}

	const FString AssetName = FPackageName::GetLongPackageAssetName(AssetPath);
	UPackage* const Package = CreatePackage(*AssetPath);
	Package->FullyLoad();
	UBlendSpace* BlendSpace = FindObject<UBlendSpace>(Package, *AssetName);
	const bool bNew = BlendSpace == nullptr;
	if (bNew)
	{
		BlendSpace = NewObject<UBlendSpace>(Package, *AssetName, RF_Public | RF_Standalone | RF_Transactional);
	}
	BlendSpace->Modify();
	BlendSpace->SetSkeleton(Skeleton);
	while (BlendSpace->GetNumberOfBlendSamples() > 0)
	{
		BlendSpace->DeleteSample(BlendSpace->GetNumberOfBlendSamples() - 1);
	}

	// The axes are protected; reach them the way the details panel does.
	const FProperty* const AxesProperty = UBlendSpace::StaticClass()->FindPropertyByName(TEXT("BlendParameters"));
	FBlendParameter* const Speed = AxesProperty ? AxesProperty->ContainerPtrToValuePtr<FBlendParameter>(BlendSpace, 0) : nullptr;
	FBlendParameter* const Turn = AxesProperty ? AxesProperty->ContainerPtrToValuePtr<FBlendParameter>(BlendSpace, 1) : nullptr;
	if (!Speed || !Turn)
	{
		UE_LOG(LogVaesenRidingEditor, Error, TEXT("CreateRidingBlendSpace %s: no axes to set."), *AssetPath);
		return nullptr;
	}
	Speed->DisplayName = TEXT("Speed");
	Speed->Min = MinSpeed;
	Speed->Max = MaxSpeed;
	Speed->GridNum = 8;
	Speed->bSnapToGrid = false;
	Turn->DisplayName = TEXT("Turn");
	Turn->Min = -1.0f;
	Turn->Max = 1.0f;
	Turn->GridNum = 2;
	Turn->bSnapToGrid = false;

	for (int32 Index = 0; Index < Animations.Num(); ++Index)
	{
		if (BlendSpace->AddSample(Animations[Index], FVector(Positions[Index].X, Positions[Index].Y, 0.0)) == INDEX_NONE)
		{
			UE_LOG(LogVaesenRidingEditor, Error, TEXT("CreateRidingBlendSpace %s: %s doesn't fit at (%s)."), *AssetPath, *GetNameSafe(Animations[Index]), *Positions[Index].ToString());
			return nullptr;
		}
	}
	BlendSpace->ValidateSampleData();
	BlendSpace->ResampleData();
	BlendSpace->PostEditChange();
	BlendSpace->MarkPackageDirty();
	if (bNew)
	{
		FAssetRegistryModule::AssetCreated(BlendSpace);
	}
	return BlendSpace;
}
