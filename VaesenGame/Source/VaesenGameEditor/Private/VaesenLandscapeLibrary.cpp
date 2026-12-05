#include "VaesenLandscapeLibrary.h"

#include "Editor.h"
#include "Landscape.h"
#include "LandscapeInfo.h"
#include "LandscapeProxy.h"
#include "Materials/MaterialInterface.h"
#include "Misc/FileHelper.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenLandscape, Log, All);

ALandscape* UVaesenLandscapeLibrary::CreateLandscapeFromHeights(const FString& HeightFile, int32 Components, FVector Location, FVector Scale, UMaterialInterface* Material)
{
	// One section of 63 squares in each component: the editor's own default for a new landscape.
	constexpr int32 SectionsPerComponent = 1;
	constexpr int32 QuadsPerSection = 63;

	UWorld* World = GEditor ? GEditor->GetEditorWorldContext().World() : nullptr;
	if (!World || Components < 1 || Components > 32)
	{
		UE_LOG(LogVaesenLandscape, Error, TEXT("No level open in the editor, or a size that isn't 1-32 components (%d)."), Components);
		return nullptr;
	}

	const int32 Side = Components * SectionsPerComponent * QuadsPerSection + 1;

	TArray<uint8> Bytes;
	if (!FFileHelper::LoadFileToArray(Bytes, *HeightFile) || Bytes.Num() != Side * Side * 2)
	{
		UE_LOG(LogVaesenLandscape, Error, TEXT("%s should hold %d x %d 16-bit heights (%d bytes); it holds %d bytes."), *HeightFile, Side, Side, Side * Side * 2, Bytes.Num());
		return nullptr;
	}

	TArray<uint16> Heights;
	Heights.SetNumUninitialized(Side * Side);
	FMemory::Memcpy(Heights.GetData(), Bytes.GetData(), Bytes.Num());

	// Keyed by an empty id, as the editor's New Landscape does: the heights of the landscape itself, not of an edit layer.
	TMap<FGuid, TArray<uint16>> HeightsPerLayer;
	HeightsPerLayer.Add(FGuid(), MoveTemp(Heights));
	TMap<FGuid, TArray<FLandscapeImportLayerInfo>> PaintPerLayer;
	PaintPerLayer.Add(FGuid(), TArray<FLandscapeImportLayerInfo>());

	ALandscape* Landscape = World->SpawnActor<ALandscape>(Location, FRotator::ZeroRotator);
	if (!Landscape)
	{
		return nullptr;
	}

	Landscape->LandscapeMaterial = Material;
	Landscape->SetActorRelativeScale3D(Scale);
	Landscape->StaticLightingLOD = 0;
	Landscape->Import(FGuid::NewGuid(), 0, 0, Side - 1, Side - 1, SectionsPerComponent, QuadsPerSection, HeightsPerLayer, nullptr, PaintPerLayer,
		ELandscapeImportAlphamapType::Additive, TArrayView<const FLandscapeLayer>());

	if (ULandscapeInfo* Info = Landscape->GetLandscapeInfo())
	{
		Info->UpdateLayerInfoMap(Landscape);
	}

	Landscape->RegisterAllComponents();
	Landscape->MarkPackageDirty();
	return Landscape;
}
