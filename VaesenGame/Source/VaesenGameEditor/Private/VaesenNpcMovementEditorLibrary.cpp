#include "VaesenNpcMovementEditorLibrary.h"

#include "Animation/AnimData/IAnimationDataController.h"
#include "Animation/AnimSequence.h"
#include "Animation/Skeleton.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "Engine/SkeletalMesh.h"
#include "Misc/PackageName.h"
#include "PoseSearch/PoseSearchDatabase.h"
#include "PoseSearch/PoseSearchDerivedData.h"
#include "PoseSearch/PoseSearchSchema.h"
#include "UObject/Package.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpcMovementEditor, Log, All);

namespace
{
	template <typename AssetType>
	AssetType* FindOrMakeAsset(const FString& AssetPath, bool& bOutNew)
	{
		const FString AssetName = FPackageName::GetLongPackageAssetName(AssetPath);
		UPackage* const Package = CreatePackage(*AssetPath);
		Package->FullyLoad();
		AssetType* Asset = FindObject<AssetType>(Package, *AssetName);
		bOutNew = Asset == nullptr;
		return Asset ? Asset : NewObject<AssetType>(Package, *AssetName, RF_Public | RF_Standalone | RF_Transactional);
	}

	void FinishAsset(UObject* Asset, bool bNew)
	{
		Asset->PostEditChange();
		Asset->MarkPackageDirty();
		if (bNew)
		{
			FAssetRegistryModule::AssetCreated(Asset);
		}
	}
}

void UVaesenNpcMovementEditorLibrary::CleanAnimation(UAnimSequence* Animation)
{
	if (!Animation)
	{
		return;
	}
	Animation->Modify();
	Animation->Notifies.Reset();
	Animation->AnimNotifyTracks.Reset();
	Animation->AuthoredSyncMarkers.Reset();
	Animation->RefreshCacheData();
	Animation->GetController().RemoveAllCurvesOfType(ERawCurveTrackTypes::RCT_Float);
	Animation->bEnableRootMotion = true;
	Animation->RootMotionRootLock = ERootMotionRootLock::RefPose;
	// Motion matching reads the poses with the root's movement in them unless this is on, and then counts it twice.
	Animation->bForceRootLock = true;
	Animation->PostEditChange();
	Animation->MarkPackageDirty();
}

FVector UVaesenNpcMovementEditorLibrary::MeasureRootMotion(const UAnimSequence* Animation)
{
	if (!Animation)
	{
		return FVector::ZeroVector;
	}
	const FTransform Start = Animation->ExtractRootTrackTransform(FAnimExtractContext(0.0), nullptr);
	float Turned = 0.0f;
	float Before = (float)Start.Rotator().Yaw;
	const double Length = Animation->GetPlayLength();
	FTransform At = Start;
	for (double Time = 0.0; Time < Length + 1.0 / 30.0; Time += 1.0 / 30.0)
	{
		At = Animation->ExtractRootTrackTransform(FAnimExtractContext(FMath::Min(Time, Length)), nullptr);
		const float Yaw = (float)At.Rotator().Yaw;
		Turned += FMath::FindDeltaAngleDegrees(Before, Yaw);
		Before = Yaw;
	}
	const FVector Moved = Start.InverseTransformPosition(At.GetTranslation());
	// The mannequin looks along Y, its right is -X.
	return FVector(Moved.Y, -Moved.X, Turned);
}

UPoseSearchDatabase* UVaesenNpcMovementEditorLibrary::CreateWalkDatabase(const FString& SchemaPath, const FString& DatabasePath, USkeletalMesh* Mesh, const TArray<UAnimSequence*>& Animations)
{
	if (!Mesh || !Mesh->GetSkeleton() || Animations.IsEmpty() || Animations.Contains(nullptr))
	{
		UE_LOG(LogVaesenNpcMovementEditor, Error, TEXT("CreateWalkDatabase %s: needs a mesh with a skeleton, and animations."), *DatabasePath);
		return nullptr;
	}

	// The engine's own channels for walking about: the way gone and to go, and where the feet are and go.
	bool bNewSchema = false;
	UPoseSearchSchema* const Schema = FindOrMakeAsset<UPoseSearchSchema>(SchemaPath, bNewSchema);
	if (bNewSchema)
	{
		Schema->AddSkeleton(Mesh->GetSkeleton());
		Schema->AddDefaultChannels();
		FinishAsset(Schema, true);
	}

	bool bNewDatabase = false;
	UPoseSearchDatabase* const Database = FindOrMakeAsset<UPoseSearchDatabase>(DatabasePath, bNewDatabase);
	Database->Modify();
	Database->Schema = Schema;
	Database->PreviewMesh = Mesh;
	// A few seconds of animation: every pose is looked at.
	Database->PoseSearchMode = EPoseSearchMode::BruteForce;
	for (int32 Index = Database->GetNumAnimationAssets() - 1; Index >= 0; --Index)
	{
		Database->RemoveAnimationAssetAt(Index);
	}
	for (UAnimSequence* Animation : Animations)
	{
		FPoseSearchDatabaseAnimationAsset Asset;
		Asset.AnimAsset = Animation;
		Database->AddAnimationAsset(Asset);
	}
	FinishAsset(Database, bNewDatabase);

	using namespace UE::PoseSearch;
	if (FAsyncPoseSearchDatabasesManagement::RequestAsyncBuildIndex(Database, ERequestAsyncBuildFlag::NewRequest | ERequestAsyncBuildFlag::WaitForCompletion) != EAsyncBuildIndexResult::Success)
	{
		UE_LOG(LogVaesenNpcMovementEditor, Error, TEXT("CreateWalkDatabase %s: the animations could not be indexed."), *DatabasePath);
		return nullptr;
	}
	return Database;
}
