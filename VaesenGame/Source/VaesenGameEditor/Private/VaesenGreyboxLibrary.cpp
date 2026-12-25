#include "VaesenGreyboxLibrary.h"

#include "AssetRegistry/AssetRegistryModule.h"
#include "Components/HierarchicalInstancedStaticMeshComponent.h"
#include "Engine/Level.h"
#include "Engine/StaticMesh.h"
#include "Engine/Texture2D.h"
#include "Engine/World.h"
#include "HAL/FileManager.h"
#include "LevelInstance/LevelInstanceActor.h"
#include "MaterialEditingLibrary.h"
#include "Materials/Material.h"
#include "Materials/MaterialExpressionCollectionParameter.h"
#include "Materials/MaterialInterface.h"
#include "Materials/MaterialParameterCollection.h"
#include "MeshDescription.h"
#include "Misc/FileHelper.h"
#include "Misc/PackageName.h"
#include "PhysicsEngine/BodySetup.h"
#include "StaticMeshAttributes.h"
#include "UObject/Package.h"
#include "StaticMeshResources.h"
#include "StaticMeshCompiler.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenGreybox, Log, All);

namespace
{
#pragma pack(push, 1)
	struct FFileCorner
	{
		float Position[3];
		float Normal[3];
		uint8 Colour[4];
	};
#pragma pack(pop)

	/** The asset at a package path if there is one (in memory or on disk), else a new one. */
	template <typename T>
	T* FindOrCreateAsset(const FString& PackagePath, bool& bOutNew)
	{
		const FString Name = FPackageName::GetShortName(PackagePath);
		T* Asset = LoadObject<T>(nullptr, *(PackagePath + TEXT(".") + Name), nullptr, LOAD_NoWarn | LOAD_Quiet);
		bOutNew = Asset == nullptr;
		if (!Asset)
		{
			Asset = NewObject<T>(CreatePackage(*PackagePath), *Name, RF_Public | RF_Standalone);
		}
		return Asset;
	}
}

UStaticMesh* UVaesenGreyboxLibrary::CreateStaticMeshFromFile(const FString& File, const FString& PackagePath, UMaterialInterface* Material, bool bCollide)
{
	TArray<uint8> Bytes;
	if (!FFileHelper::LoadFileToArray(Bytes, *File) || Bytes.Num() < 8 || FMemory::Memcmp(Bytes.GetData(), "VMSH", 4) != 0)
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("%s is not a .vmsh file."), *File);
		return nullptr;
	}
	int32 Corners = 0;
	FMemory::Memcpy(&Corners, Bytes.GetData() + 4, 4);
	if (Corners < 3 || Corners % 3 != 0 || Bytes.Num() != 8 + static_cast<int64>(Corners) * sizeof(FFileCorner))
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("%s says it has %d corners but holds %d bytes."), *File, Corners, Bytes.Num());
		return nullptr;
	}
	const FFileCorner* const Data = reinterpret_cast<const FFileCorner*>(Bytes.GetData() + 8);

	FMeshDescription Description;
	FStaticMeshAttributes Attributes(Description);
	Attributes.Register();
	TVertexAttributesRef<FVector3f> Positions = Attributes.GetVertexPositions();
	TVertexInstanceAttributesRef<FVector3f> Normals = Attributes.GetVertexInstanceNormals();
	TVertexInstanceAttributesRef<FVector3f> Tangents = Attributes.GetVertexInstanceTangents();
	TVertexInstanceAttributesRef<float> Signs = Attributes.GetVertexInstanceBinormalSigns();
	TVertexInstanceAttributesRef<FVector4f> Colours = Attributes.GetVertexInstanceColors();
	TVertexInstanceAttributesRef<FVector2f> UVs = Attributes.GetVertexInstanceUVs();
	UVs.SetNumChannels(1);

	static const FName SlotName(TEXT("Greybox"));
	const FPolygonGroupID Group = Description.CreatePolygonGroup();
	Attributes.GetPolygonGroupMaterialSlotNames()[Group] = SlotName;
	Description.ReserveNewVertices(Corners);
	Description.ReserveNewVertexInstances(Corners);
	Description.ReserveNewTriangles(Corners / 3);

	for (int32 First = 0; First < Corners; First += 3)
	{
		FVertexInstanceID Triangle[3];
		for (int32 Index = 0; Index < 3; ++Index)
		{
			const FFileCorner& Corner = Data[First + Index];
			const FVertexID Vertex = Description.CreateVertex();
			Positions[Vertex] = FVector3f(Corner.Position[0], Corner.Position[1], Corner.Position[2]);
			const FVertexInstanceID Instance = Description.CreateVertexInstance(Vertex);
			const FVector3f Normal = FVector3f(Corner.Normal[0], Corner.Normal[1], Corner.Normal[2]).GetSafeNormal(UE_SMALL_NUMBER, FVector3f::UpVector);
			Normals[Instance] = Normal;
			// Nothing is mapped onto these meshes, so any direction across the face does for a tangent.
			const FVector3f Across = FMath::Abs(Normal.Z) < 0.9f ? FVector3f::UpVector : FVector3f::ForwardVector;
			Tangents[Instance] = FVector3f::CrossProduct(Across, Normal).GetSafeNormal();
			Signs[Instance] = 1.0f;
			// Kept as the same bytes in the built mesh: the material reads them as colours on screen (or, for smoke
			// and birds, as numbers: there the fourth one counts too).
			Colours[Instance] = FVector4f(FLinearColor::FromSRGBColor(FColor(Corner.Colour[0], Corner.Colour[1], Corner.Colour[2], Corner.Colour[3])));
			UVs.Set(Instance, 0, FVector2f::ZeroVector);
			Triangle[Index] = Instance;
		}
		Description.CreateTriangle(Group, Triangle);
	}

	bool bNew = false;
	UStaticMesh* const Mesh = FindOrCreateAsset<UStaticMesh>(PackagePath, bNew);
	Mesh->Modify();
	Mesh->GetStaticMaterials().Reset();
	FStaticMaterial& Slot = Mesh->GetStaticMaterials().Emplace_GetRef(Material, SlotName, SlotName);
	Slot.UVChannelData = FMeshUVChannelInfo(1.0f);

	Mesh->SetNumSourceModels(1);
	FMeshBuildSettings& Settings = Mesh->GetSourceModel(0).BuildSettings;
	Settings.bRecomputeNormals = false;
	Settings.bRecomputeTangents = false;
	Settings.bGenerateLightmapUVs = false;
	Settings.bRemoveDegenerates = true;
	Mesh->NaniteSettings.bEnabled = false;
	Mesh->CreateMeshDescription(0, MoveTemp(Description));
	Mesh->CommitMeshDescription(0);

	if (!Mesh->GetBodySetup())
	{
		Mesh->CreateBodySetup();
	}
	UBodySetup* const Body = Mesh->GetBodySetup();
	Body->CollisionTraceFlag = bCollide ? CTF_UseComplexAsSimple : CTF_UseDefault;
	Body->bDoubleSidedGeometry = true;
	Body->InvalidatePhysicsData();

	Mesh->Build(true);
	Mesh->PostEditChange();
	Mesh->MarkPackageDirty();
	if (bNew)
	{
		FAssetRegistryModule::AssetCreated(Mesh);
	}
	return Mesh;
}

UTexture2D* UVaesenGreyboxLibrary::CreateTextureFromFile(const FString& File, const FString& PackagePath, int32 Size, bool bTile)
{
	TArray<uint8> Bytes;
	if (Size < 1 || Size > 8192 || !FFileHelper::LoadFileToArray(Bytes, *File) || Bytes.Num() != static_cast<int64>(Size) * Size * 4)
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("%s should hold %d x %d pixels of 4 bytes; it holds %d bytes."), *File, Size, Size, Bytes.Num());
		return nullptr;
	}

	bool bNew = false;
	UTexture2D* const Texture = FindOrCreateAsset<UTexture2D>(PackagePath, bNew);
	Texture->Modify();
	Texture->Source.Init(Size, Size, 1, 1, TSF_BGRA8, Bytes.GetData());
	Texture->SRGB = true;
	Texture->CompressionSettings = TC_Default;
	Texture->MipGenSettings = TMGS_FromTextureGroup;
	Texture->LODGroup = TEXTUREGROUP_World;
	Texture->AddressX = bTile ? TA_Wrap : TA_Clamp;
	Texture->AddressY = bTile ? TA_Wrap : TA_Clamp;
	Texture->PostEditChange();
	Texture->MarkPackageDirty();
	if (bNew)
	{
		FAssetRegistryModule::AssetCreated(Texture);
	}
	return Texture;
}

UMaterialParameterCollection* UVaesenGreyboxLibrary::CreateParameterCollection(const FString& PackagePath, const TArray<FName>& Scalars)
{
	bool bNew = false;
	UMaterialParameterCollection* const Collection = FindOrCreateAsset<UMaterialParameterCollection>(PackagePath, bNew);
	Collection->Modify();
	// Those already there keep their ids: materials find a parameter by its id.
	for (const FName& Name : Scalars)
	{
		if (!Collection->ScalarParameters.ContainsByPredicate([&Name](const FCollectionScalarParameter& Parameter) { return Parameter.ParameterName == Name; }))
		{
			FCollectionScalarParameter Parameter;
			Parameter.ParameterName = Name;
			Parameter.DefaultValue = 0.0f;
			Parameter.Id = FGuid::NewGuid();
			Collection->ScalarParameters.Add(Parameter);
		}
	}
	Collection->PostEditChange();
	Collection->MarkPackageDirty();
	if (bNew)
	{
		FAssetRegistryModule::AssetCreated(Collection);
	}
	return Collection;
}

UMaterialExpression* UVaesenGreyboxLibrary::AddCollectionParameter(UMaterial* Material, UMaterialParameterCollection* Collection, FName Name, int32 X, int32 Y)
{
	if (!Material || !Collection || !Collection->GetParameterId(Name).IsValid())
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("No parameter %s in the collection."), *Name.ToString());
		return nullptr;
	}

	UMaterialExpressionCollectionParameter* const Node = Cast<UMaterialExpressionCollectionParameter>(
		UMaterialEditingLibrary::CreateMaterialExpression(Material, UMaterialExpressionCollectionParameter::StaticClass(), X, Y));
	if (Node)
	{
		Node->Collection = Collection;
		Node->ParameterName = Name;
		Node->ParameterId = Collection->GetParameterId(Name);
	}
	return Node;
}

bool UVaesenGreyboxLibrary::KeepActorsInOwnFiles(UWorld* World)
{
	if (!World || !World->PersistentLevel || World->IsPartitionedWorld())
	{
		return false;
	}
	World->PersistentLevel->ConvertAllActorsToPackaging(true);
	World->PersistentLevel->MarkPackageDirty();
	return World->PersistentLevel->IsUsingExternalActors();
}

int32 UVaesenGreyboxLibrary::DeleteLeftoverActorFiles(UWorld* World)
{
	if (!World || !World->PersistentLevel || World->IsPartitionedWorld() || !World->PersistentLevel->IsUsingExternalActors())
	{
		return 0;
	}

	TSet<FString> Kept;
	for (const AActor* const Actor : World->PersistentLevel->Actors)
	{
		if (const UPackage* const Package = IsValid(Actor) ? Actor->GetExternalPackage() : nullptr)
		{
			Kept.Add(FPaths::ConvertRelativePathToFull(FPackageName::LongPackageNameToFilename(Package->GetName(), FPackageName::GetAssetPackageExtension())));
		}
	}

	const FString Folder = FPaths::ConvertRelativePathToFull(FPackageName::LongPackageNameToFilename(ULevel::GetExternalActorsPath(World->GetOutermost()->GetName())));
	TArray<FString> Files;
	IFileManager::Get().FindFilesRecursive(Files, *Folder, TEXT("*.uasset"), true, false);
	int32 Deleted = 0;
	for (const FString& File : Files)
	{
		const FString Full = FPaths::ConvertRelativePathToFull(File);
		if (!Kept.Contains(Full) && IFileManager::Get().Delete(*Full))
		{
			++Deleted;
		}
	}
	UE_LOG(LogVaesenGreybox, Display, TEXT("%s: %d actor files, %d leftovers deleted"), *World->GetName(), Files.Num() - Deleted, Deleted);
	return Deleted;
}

AActor* UVaesenGreyboxLibrary::PlaceLevel(UWorld* World, const FString& LevelPath, const FVector& Location)
{
	if (!World || !World->IsPartitionedWorld())
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("A level can only be placed in a World Partition map."));
		return nullptr;
	}

	// The level is set before the actor is finished, so that it is loaded once and at its place.
	const FTransform Place(Location);
	ALevelInstance* const Placed = World->SpawnActorDeferred<ALevelInstance>(ALevelInstance::StaticClass(), Place);
	const TSoftObjectPtr<UWorld> Level(FSoftObjectPath(LevelPath + TEXT(".") + FPackageName::GetShortName(LevelPath)));
	if (!Placed || !Placed->SetWorldAsset(Level))
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("%s cannot be placed in %s."), *LevelPath, *World->GetName());
		if (Placed)
		{
			Placed->Destroy();
		}
		return nullptr;
	}
	Placed->SetDesiredRuntimeBehavior(ELevelInstanceRuntimeBehavior::Partitioned);
	// Each actor in it says for itself whether it streams; that only holds if this one may.
	Placed->SetIsSpatiallyLoaded(true);
	Placed->FinishSpawning(Place);
	return Placed;
}

AActor* UVaesenGreyboxLibrary::PlaceMany(UWorld* World, UStaticMesh* Mesh, const TArray<FTransform>& Places, int32 StillFrom, int32 GoneFrom)
{
	AActor* const Placed = World && Mesh && Places.Num() > 0 ? World->SpawnActor<AActor>() : nullptr;
	if (!Placed)
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("Nothing to place, or nowhere to place it."));
		return nullptr;
	}
	FStaticMeshCompilingManager::Get().FinishCompilation({ Mesh });
	UHierarchicalInstancedStaticMeshComponent* const Many = NewObject<UHierarchicalInstancedStaticMeshComponent>(Placed, TEXT("Many"), RF_Transactional);
	Many->SetMobility(EComponentMobility::Static);
	Many->SetStaticMesh(Mesh);
	Many->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Many->WorldPositionOffsetDisableDistance = StillFrom;
	Many->SetCullDistances(GoneFrom * 3 / 4, GoneFrom);
	Placed->SetRootComponent(Many);
	Placed->AddInstanceComponent(Many);
	Many->RegisterComponent();
	Many->AddInstances(Places, /*bShouldReturnIndices*/ false, /*bWorldSpace*/ true);
	Many->BuildTreeIfOutdated(/*Async*/ false, /*ForceUpdate*/ true);
	// The map lets go of what is far off by the size saved with it: without one, all of it would stand at the middle of the map, and never be seen.
	Many->UpdateBounds();
	if (Many->Bounds.SphereRadius < 1.0)
	{
		UE_LOG(LogVaesenGreybox, Error, TEXT("%s has no size where it was placed."), *Mesh->GetName());
		World->DestroyActor(Placed);
		return nullptr;
	}
	return Placed;
}

bool UVaesenGreyboxLibrary::DropLastCards(UStaticMesh* Mesh, int32 Triangles)
{
	// No thing in the game is ever so small on the screen.
	constexpr float Never = 0.0001f;

	const int32 Last = Mesh ? Mesh->GetNumLODs() - 1 : 0;
	const FStaticMeshRenderData* const Drawn = Mesh ? Mesh->GetRenderData() : nullptr;
	if (Last < 1 || !Drawn || !Mesh->IsSourceModelValid(Last) || Mesh->GetNumTriangles(Last) > Triangles || Mesh->GetSourceModel(Last).ScreenSize.Default == Never)
	{
		return false;
	}
	// What the engine had worked out by itself stays for the others.
	for (int32 Index = 0; Index < Last; ++Index)
	{
		Mesh->GetSourceModel(Index).ScreenSize = FPerPlatformFloat(Drawn->ScreenSize[Index].Default);
	}
	Mesh->GetSourceModel(Last).ScreenSize = FPerPlatformFloat(Never);
	Mesh->bAutoComputeLODScreenSize = false;
	Mesh->PostEditChange();
	Mesh->MarkPackageDirty();
	return true;
}
