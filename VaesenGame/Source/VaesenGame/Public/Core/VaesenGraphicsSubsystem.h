#pragma once

#include "CoreMinimal.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "VaesenGraphicsSubsystem.generated.h"

/**
 * Chooses how richly the game is drawn the first time it runs on a computer, so that it keeps 60 frames a second there. The
 * engine by itself starts everyone at its richest. Chosen once and kept in GameUserSettings.ini; what the player sets
 * afterwards stands. Raise CurrentChoice when the choice itself is made anew, and it is made once more for everyone.
 */
UCLASS()
class VAESENGAME_API UVaesenGraphicsSubsystem : public UGameInstanceSubsystem
{
	GENERATED_BODY()

public:
	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;
	virtual void Initialize(FSubsystemCollectionBase& Collection) override;
};
