#include "Core/VaesenGraphicsSubsystem.h"

#include "Engine/Engine.h"
#include "GameFramework/GameUserSettings.h"
#include "Misc/App.h"
#include "Misc/ConfigCacheIni.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenGraphics, Log, All);

namespace VaesenGraphics
{
	const TCHAR* const Section = TEXT("Vaesen.Graphics");
	const TCHAR* const ChoiceKey = TEXT("Choice");
	constexpr int32 CurrentChoice = 1;

	/** The engine's measure of the graphics card all this was measured on, an RTX 2080: 363 to 369. */
	constexpr float Measured = 365.0f;
	/** What that card can draw of each frame in Uppsala at 60 a second, in lines, before it is scaled up to the screen. */
	constexpr float MeasuredLines = 750.0f;

	/** How much of what the RTX 2080 has a card needs for each level. Reckoned from its figures, not tried on other cards. */
	constexpr float ForEpic = 1.7f;
	constexpr float ForHigh = 0.65f;
	constexpr float ForMedium = 0.35f;

	enum ELevel : int32 { Low, Medium, High, Epic };
}

bool UVaesenGraphicsSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
	return Super::ShouldCreateSubsystem(Outer) && !IsRunningDedicatedServer() && !GIsEditor && FApp::CanEverRender();
}

void UVaesenGraphicsSubsystem::Initialize(FSubsystemCollectionBase& Collection)
{
	Super::Initialize(Collection);

	int32 Choice = 0;
	GConfig->GetInt(VaesenGraphics::Section, VaesenGraphics::ChoiceKey, Choice, GGameUserSettingsIni);
	UGameUserSettings* const Settings = GEngine ? GEngine->GetGameUserSettings() : nullptr;
	if (!Settings || Choice >= VaesenGraphics::CurrentChoice)
	{
		return;
	}

	Settings->RunHardwareBenchmark();
	const float Card = Settings->GetLastGPUBenchmarkResult();
	int32 Lines = Settings->GetScreenResolution().Y;
	if (Settings->GetFullscreenMode() != EWindowMode::Windowed)
	{
		Lines = Settings->GetDesktopResolution().Y;
	}
	// Without a measure (0) it is taken for a card like the one this was measured on.
	const float Strength = Card > 0.0f ? Card / VaesenGraphics::Measured : 1.0f;
	const int32 Level = Strength >= VaesenGraphics::ForEpic ? VaesenGraphics::Epic
		: Strength >= VaesenGraphics::ForHigh ? VaesenGraphics::High
		: Strength >= VaesenGraphics::ForMedium ? VaesenGraphics::Medium : VaesenGraphics::Low;
	if (Level < VaesenGraphics::High)
	{
		Settings->SetOverallScalabilityLevel(Level);
	}
	else
	{
		// What costs most and shows least goes by the card. How far things are seen, and how sharp they are, stays at its best.
		Settings->SetOverallScalabilityLevel(VaesenGraphics::Epic);
		Settings->SetAntiAliasingQuality(Level);
		Settings->SetShadowQuality(Level);
		Settings->SetGlobalIlluminationQuality(Level);
		Settings->SetReflectionQuality(Level);
		Settings->SetPostProcessingQuality(Level);
		Settings->SetVisualEffectQuality(Level);
	}
	const float Share = 100.0f * VaesenGraphics::MeasuredLines * FMath::Sqrt(FMath::Min(Strength, 1.0f)) / FMath::Max(Lines, 1);
	Settings->SetResolutionScaleValueEx(FMath::Clamp(Share, 50.0f, 100.0f));

	// ApplyNonResolutionSettings leaves the levels alone until the engine has started, which it has not yet. This does not.
	Settings->ApplyHardwareBenchmarkResults();
	GConfig->SetInt(VaesenGraphics::Section, VaesenGraphics::ChoiceKey, VaesenGraphics::CurrentChoice, GGameUserSettingsIni);
	GConfig->Flush(false, GGameUserSettingsIni);
	UE_LOG(LogVaesenGraphics, Display, TEXT("Graphics card measured at %.0f, %d lines: level %d, %.0f%% drawn"), Card, Lines, Level, Settings->GetResolutionScaleNormalized() * 100.0f);
}
