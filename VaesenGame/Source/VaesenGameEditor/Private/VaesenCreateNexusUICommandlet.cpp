#include "VaesenCreateNexusUICommandlet.h"

#include "AssetRegistry/AssetRegistryModule.h"
#include "AssetToolsModule.h"
#include "AutomatedAssetImportData.h"
#include "Blueprint/WidgetTree.h"
#include "Components/Border.h"
#include "Components/ButtonSlot.h"
#include "Components/HorizontalBox.h"
#include "Components/HorizontalBoxSlot.h"
#include "Components/Image.h"
#include "Components/Overlay.h"
#include "Components/OverlaySlot.h"
#include "Components/ScaleBox.h"
#include "Components/ScrollBox.h"
#include "Components/SizeBox.h"
#include "Components/Spacer.h"
#include "Components/VerticalBox.h"
#include "Components/VerticalBoxSlot.h"
#include "Components/WidgetSwitcher.h"
#include "Components/WrapBox.h"
#include "Engine/Font.h"
#include "Engine/FontFace.h"
#include "Misc/FileHelper.h"
#include "Engine/Texture2D.h"
#include "HAL/FileManager.h"
#include "IAssetTools.h"
#include "Kismet2/BlueprintEditorUtils.h"
#include "Kismet2/KismetEditorUtilities.h"
#include "Misc/PackageName.h"
#include "Misc/Paths.h"
#include "UI/Inventory/VaesenCharacterSummaryWidget.h"
#include "UI/Login/VaesenLoginProgressWidget.h"
#include "UI/Login/VaesenLoginWidget.h"
#include "UI/Inventory/VaesenEquipmentPanelWidget.h"
#include "UI/Inventory/VaesenEquipmentSlotWidget.h"
#include "UI/Inventory/VaesenInventoryPanelWidget.h"
#include "UI/Inventory/VaesenInventoryScreenWidget.h"
#include "UI/Inventory/VaesenInventorySlotWidget.h"
#include "UI/Inventory/VaesenItemDetailsWidget.h"
#include "UI/Inventory/VaesenItemTooltipWidget.h"
#include "UI/Inventory/VaesenQuickBarWidget.h"
#include "UI/Inventory/VaesenQuickSlotWidget.h"
#include "UI/Menu/VaesenGameMenuWidget.h"
#include "UI/Nexus/NexusUITheme.h"
#include "UI/Nexus/NexusWidgets.h"
#include "UI/Nexus/VaesenOrnateButton.h"
#include "Components/Button.h"
#include "Components/TextBlock.h"
#include "UObject/SavePackage.h"
#include "WidgetBlueprint.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNexusUI, Log, All);

namespace VaesenNexusUI
{
	const TCHAR* TextureFolder = TEXT("/Game/Nexus/UI/Textures");
	const TCHAR* ThemePath = TEXT("/Game/Nexus/UI/DA_NexusUITheme");
	const TCHAR* WidgetFolder = TEXT("/Game/Nexus/UI/Widgets/");

	const TCHAR* FontFolder = TEXT("/Game/Nexus/UI/Fonts");
	const TCHAR* TitleFontName = TEXT("F_Nexus_Title");
	const TCHAR* BodyFontName = TEXT("F_Nexus_Body");

	// The inventory's measures at 1920x1080 (the UI kit's layout).
	constexpr float HeaderHeight = 88.0f;
	constexpr float FooterHeight = 64.0f;
	constexpr float PagePadding = 36.0f;
	constexpr float Gap = 24.0f;
	constexpr float LeftWidth = 400.0f;
	constexpr float RightWidth = 420.0f;
	constexpr float SlotWidth = 138.0f;
	constexpr float SlotHeight = 118.0f;
	constexpr float SlotGap = 10.0f;
	constexpr float SmallSlot = 76.0f;

	FString WidgetPath(const TCHAR* Name)
	{
		return FString(WidgetFolder) + Name;
	}

	bool Save(UObject* Asset)
	{
		UPackage* Package = Asset->GetOutermost();
		Package->MarkPackageDirty();
		const FString FileName = FPackageName::LongPackageNameToFilename(Package->GetName(), FPackageName::GetAssetPackageExtension());
		FSavePackageArgs Args;
		Args.TopLevelFlags = RF_Public | RF_Standalone;
		Args.SaveFlags = SAVE_NoError;
		const bool bSaved = UPackage::SavePackage(Package, Asset, *FileName, Args);
		UE_LOG(LogVaesenNexusUI, Display, TEXT("%s %s"), bSaved ? TEXT("Saved") : TEXT("FAILED to save"), *FileName);
		return bSaved;
	}

	/** Whether the asset's file is there: asked of the disk, as a file removed in this run is still known as a package. */
	bool AssetFileExists(const FString& PackagePath)
	{
		return IFileManager::Get().FileExists(*FPackageName::LongPackageNameToFilename(PackagePath, FPackageName::GetAssetPackageExtension()));
	}

	/** Removes an asset's file, so it is made anew. Only before anything has loaded it. */
	void DeleteAssetFile(const FString& PackagePath)
	{
		const FString FileName = FPackageName::LongPackageNameToFilename(PackagePath, FPackageName::GetAssetPackageExtension());
		if (IFileManager::Get().FileExists(*FileName))
		{
			IFileManager::Get().Delete(*FileName, false, true);
		}
	}

	// ---- Textures ----

	UTexture2D* LoadTexture(const TCHAR* Name)
	{
		const FString ObjectPath = FString::Printf(TEXT("%s/%s.%s"), TextureFolder, Name, Name);
		UTexture2D* Texture = LoadObject<UTexture2D>(nullptr, *ObjectPath);
		if (!Texture)
		{
			UE_LOG(LogVaesenNexusUI, Warning, TEXT("Texture %s not found."), *ObjectPath);
		}
		return Texture;
	}

	void ImportTextures(bool bReplace)
	{
		const FString SourceFolder = FPaths::ConvertRelativePathToFull(FPaths::ProjectDir() / TEXT("../Scripts/NexusUI/Textures"));
		TArray<FString> Files;
		IFileManager::Get().FindFiles(Files, *(SourceFolder / TEXT("*.png")), true, false);
		if (Files.IsEmpty())
		{
			UE_LOG(LogVaesenNexusUI, Error, TEXT("No pictures in %s."), *SourceFolder);
			return;
		}

		UAutomatedAssetImportData* ImportData = NewObject<UAutomatedAssetImportData>();
		ImportData->DestinationPath = TextureFolder;
		ImportData->bReplaceExisting = true;
		for (const FString& File : Files)
		{
			const FString PackagePath = FString(TextureFolder) / FPaths::GetBaseFilename(File);
			if (bReplace || !AssetFileExists(PackagePath))
			{
				ImportData->Filenames.Add(SourceFolder / File);
			}
		}
		if (ImportData->Filenames.IsEmpty())
		{
			UE_LOG(LogVaesenNexusUI, Display, TEXT("Every texture is already there."));
			return;
		}

		IAssetTools& AssetTools = FModuleManager::LoadModuleChecked<FAssetToolsModule>("AssetTools").Get();
		for (UObject* Imported : AssetTools.ImportAssetsAutomated(ImportData))
		{
			UTexture2D* Texture = Cast<UTexture2D>(Imported);
			if (!Texture)
			{
				continue;
			}
			// UI pictures: drawn at their own size, never streamed or mipped, colours as painted.
			Texture->LODGroup = TEXTUREGROUP_UI;
			Texture->CompressionSettings = TC_EditorIcon; // uncompressed RGBA, what "UserInterface2D" is
			Texture->SRGB = true;
			Texture->MipGenSettings = TMGS_NoMipmaps;
			Texture->NeverStream = true;
			Texture->PostEditChange();
			Save(Texture);
		}
	}

	// ---- Theme ----

	FSlateBrush Picture(const TCHAR* Name)
	{
		FSlateBrush Brush;
		if (UTexture2D* Texture = LoadTexture(Name))
		{
			Brush.SetResourceObject(Texture);
			// From the source: the built texture may not be ready this soon after its import.
			Brush.ImageSize = FVector2D(Texture->Source.GetSizeX(), Texture->Source.GetSizeY());
		}
		Brush.DrawAs = ESlateBrushDrawType::Image;
		return Brush;
	}

	/** A nine-slice: the edges keep their size, the middle stretches. Margins are fractions of the picture. */
	FSlateBrush Boxed(const TCHAR* Name, float Horizontal, float Vertical)
	{
		FSlateBrush Brush = Picture(Name);
		Brush.DrawAs = ESlateBrushDrawType::Box;
		Brush.Margin = FMargin(Horizontal, Vertical);
		return Brush;
	}

	FSlateBrush Tiled(const TCHAR* Name)
	{
		FSlateBrush Brush = Picture(Name);
		Brush.Tiling = ESlateBrushTileType::Both;
		return Brush;
	}

	// ---- Fonts ----

	/**
	 * A Font asset with one typeface per weight, each from its own file in Scripts/NexusUI/Fonts (the static files of
	 * the family: a variable font shows only its default weight here). The first weight is the default.
	 */
	UFont* CreateFont(const TCHAR* Name, const TCHAR* Family, std::initializer_list<const TCHAR*> Weights, bool bReplace)
	{
		const FString FontPackagePath = FString(FontFolder) / Name;
		const FString FontObjectPath = FontPackagePath + TEXT(".") + Name;
		if (AssetFileExists(FontPackagePath) && !bReplace)
		{
			return LoadObject<UFont>(nullptr, *FontObjectPath);
		}

		const FString SourceFolder = FPaths::ConvertRelativePathToFull(FPaths::ProjectDir() / TEXT("../Scripts/NexusUI/Fonts"));
		UPackage* FontPackage = CreatePackage(*FontPackagePath);
		UFont* Font = NewObject<UFont>(FontPackage, Name, RF_Public | RF_Standalone);
		Font->FontCacheType = EFontCacheType::Runtime;
		FAssetRegistryModule::AssetCreated(Font);

		for (const TCHAR* Weight : Weights)
		{
			const FString FileName = SourceFolder / FString::Printf(TEXT("%s-%s.ttf"), Family, Weight);
			TArray<uint8> Bytes;
			if (!FFileHelper::LoadFileToArray(Bytes, *FileName))
			{
				UE_LOG(LogVaesenNexusUI, Error, TEXT("Font file %s not found."), *FileName);
				continue;
			}
			const FString FaceName = FString::Printf(TEXT("FF_%s_%s"), Family, Weight);
			UPackage* FacePackage = CreatePackage(*(FString(FontFolder) / FaceName));
			UFontFace* Face = NewObject<UFontFace>(FacePackage, *FaceName, RF_Public | RF_Standalone);
			Face->SourceFilename = FileName;
			Face->FontFaceData->SetData(MoveTemp(Bytes));
			Face->CacheSubFaces();
			FAssetRegistryModule::AssetCreated(Face);
			Save(Face);

			FTypefaceEntry& Entry = Font->GetMutableInternalCompositeFont().DefaultTypeface.Fonts.AddDefaulted_GetRef();
			Entry.Name = Weight;
			Entry.Font = FFontData(Face);
		}
		Save(Font);
		return Font;
	}

	void CreateFonts(bool bReplace)
	{
		CreateFont(TitleFontName, TEXT("Cinzel"), { TEXT("Regular"), TEXT("Medium"), TEXT("SemiBold"), TEXT("Bold") }, bReplace);
		CreateFont(BodyFontName, TEXT("CormorantGaramond"), { TEXT("Regular"), TEXT("Medium"), TEXT("MediumItalic"), TEXT("SemiBold"), TEXT("Bold"), TEXT("Italic") }, bReplace);
	}

	UFont* LoadFont(const TCHAR* Name)
	{
		return LoadObject<UFont>(nullptr, *(FString(FontFolder) / Name + TEXT(".") + Name));
	}

	void CreateTheme()
	{
		if (AssetFileExists(ThemePath))
		{
			UE_LOG(LogVaesenNexusUI, Display, TEXT("%s already exists; leaving it alone."), ThemePath);
			return;
		}

		UPackage* Package = CreatePackage(ThemePath);
		// The constructor has the palette, the text roles and the colours of every state; the pictures go in here.
		UNexusUITheme* Theme = NewObject<UNexusUITheme>(Package, TEXT("DA_NexusUITheme"), RF_Public | RF_Standalone);
		FAssetRegistryModule::AssetCreated(Theme);

		if (const UFont* Title = LoadFont(TitleFontName))
		{
			Theme->TitleFont = Title;
		}
		if (const UFont* Body = LoadFont(BodyFontName))
		{
			Theme->BodyFont = Body;
		}

		const auto SetBrush = [Theme](ENexusBrush Brush, const FSlateBrush& Value)
		{
			Theme->Brushes[static_cast<int32>(Brush)] = Value;
		};
		SetBrush(ENexusBrush::PanelBackground, Tiled(TEXT("T_UI_Panel_Background")));
		// The kit's transparent frame: an eighth of the picture on each side is corner.
		SetBrush(ENexusBrush::PanelFrame, Boxed(TEXT("T_UI_Frame_Transparent"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::InsetFrame, Boxed(TEXT("T_UI_Inset_Frame"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::Divider, Picture(TEXT("T_UI_Divider")));
		SetBrush(ENexusBrush::Ornament, Picture(TEXT("T_UI_Ornament")));
		SetBrush(ENexusBrush::SlotEmpty, Boxed(TEXT("T_UI_Slot_Empty"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::SlotHover, Boxed(TEXT("T_UI_Slot_Hover"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::SlotSelected, Boxed(TEXT("T_UI_Slot_Selected"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::SlotRefused, Boxed(TEXT("T_UI_Slot_Refused"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::RarityUncommon, Boxed(TEXT("T_UI_Slot_Uncommon"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::RarityRare, Boxed(TEXT("T_UI_Slot_Rare"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::RarityEpic, Boxed(TEXT("T_UI_Slot_Epic"), 0.125f, 0.125f));
		SetBrush(ENexusBrush::KeyCap, Boxed(TEXT("T_UI_KeyCap"), 0.25f, 0.25f));
		SetBrush(ENexusBrush::LoginBackground, Picture(TEXT("T_UI_Login_Background")));
		SetBrush(ENexusBrush::Logo, Picture(TEXT("T_UI_Logo_Vaesen")));
		SetBrush(ENexusBrush::Vignette, Picture(TEXT("T_UI_Vignette")));
		// The ornate button is drawn 144 high and shown at that height (scaled as a whole), so the ends, a tenth of
		// the picture each, keep their shape and only the middle is made longer.
		SetBrush(ENexusBrush::OrnatePlate, Boxed(TEXT("T_UI_OrnateButton_Plate"), 0.1f, 0.5f));
		SetBrush(ENexusBrush::OrnateFrame, Boxed(TEXT("T_UI_OrnateButton_Frame"), 0.1f, 0.5f));
		SetBrush(ENexusBrush::OrnatePlateDisabled, Boxed(TEXT("T_UI_OrnateButton_Plate_Disabled"), 0.1f, 0.5f));
		SetBrush(ENexusBrush::OrnateFrameDisabled, Boxed(TEXT("T_UI_OrnateButton_Frame_Disabled"), 0.1f, 0.5f));
		SetBrush(ENexusBrush::OrnateGlow, Picture(TEXT("T_UI_OrnateButton_Glow")));

		Theme->BarBackground = Boxed(TEXT("T_UI_Bar_Frame"), 0.0625f, 0.25f);
		Theme->BarFills[static_cast<int32>(ENexusBarKind::Neutral)] = Picture(TEXT("T_UI_Bar_XP"));
		Theme->BarFills[static_cast<int32>(ENexusBarKind::Health)] = Picture(TEXT("T_UI_Bar_Health"));
		Theme->BarFills[static_cast<int32>(ENexusBarKind::Stamina)] = Picture(TEXT("T_UI_Bar_Stamina"));
		Theme->BarFills[static_cast<int32>(ENexusBarKind::Focus)] = Picture(TEXT("T_UI_Bar_Focus"));

		// Buttons keep the colours and paddings of the defaults and take the pictures.
		const FSlateBrush Normal = Boxed(TEXT("T_UI_Button_Normal"), 0.0625f, 0.125f);
		const FSlateBrush Hovered = Boxed(TEXT("T_UI_Button_Hovered"), 0.0625f, 0.125f);
		const FSlateBrush Pressed = Boxed(TEXT("T_UI_Button_Pressed"), 0.0625f, 0.125f);
		const FSlateBrush Disabled = Boxed(TEXT("T_UI_Button_Disabled"), 0.0625f, 0.125f);
		const FSlateBrush Active = Boxed(TEXT("T_UI_Button_Active"), 0.0625f, 0.125f);
		const auto Plate = [&](FButtonStyle& Style, const FSlateBrush& NormalBrush)
		{
			Style.Normal = NormalBrush;
			Style.Hovered = Hovered;
			Style.Pressed = Pressed;
			Style.Disabled = Disabled;
		};
		const auto Index = [](ENexusButtonVariant Variant) { return static_cast<int32>(Variant); };
		Plate(Theme->Buttons[Index(ENexusButtonVariant::Secondary)], Normal);
		Plate(Theme->SelectedButtons[Index(ENexusButtonVariant::Secondary)], Active);
		Plate(Theme->Buttons[Index(ENexusButtonVariant::Primary)], Active);
		Plate(Theme->SelectedButtons[Index(ENexusButtonVariant::Primary)], Active);
		// A category tab is bare until chosen; then it is a lit plate that doesn't change under the mouse.
		FButtonStyle& ChosenTab = Theme->SelectedButtons[Index(ENexusButtonVariant::Tab)];
		ChosenTab.Normal = Active;
		ChosenTab.Hovered = Active;
		ChosenTab.Pressed = Active;
		// The chosen page: a line with a diamond under the word.
		const FSlateBrush Underline = Picture(TEXT("T_UI_Nav_Selected"));
		FButtonStyle& ChosenPage = Theme->SelectedButtons[Index(ENexusButtonVariant::Nav)];
		ChosenPage.Normal = Underline;
		ChosenPage.Hovered = Underline;
		ChosenPage.Pressed = Underline;
		for (FButtonStyle* Hero : { &Theme->Buttons[Index(ENexusButtonVariant::Hero)], &Theme->SelectedButtons[Index(ENexusButtonVariant::Hero)] })
		{
			// The ends with their ornaments keep their shape; the middle stretches. The picture is as high as the button.
			Hero->Normal = Boxed(TEXT("T_UI_Button_Hero_Normal"), 0.19f, 0.5f);
			Hero->Hovered = Boxed(TEXT("T_UI_Button_Hero_Hovered"), 0.19f, 0.5f);
			Hero->Pressed = Boxed(TEXT("T_UI_Button_Hero_Pressed"), 0.19f, 0.5f);
			Hero->Disabled = Hero->Pressed;
		}
		for (FButtonStyle* Close : { &Theme->Buttons[Index(ENexusButtonVariant::Close)], &Theme->SelectedButtons[Index(ENexusButtonVariant::Close)] })
		{
			Close->Normal = Picture(TEXT("T_UI_Close_Normal"));
			Close->Hovered = Picture(TEXT("T_UI_Close_Hovered"));
			Close->Pressed = Close->Hovered;
			Close->Disabled = Close->Normal;
		}

		Save(Theme);
	}

	// ---- Widget Blueprints ----

	/** Builds widgets into one blueprint's tree. Named widgets are variables (what BindWidget binds to). */
	struct FBuilder
	{
		UWidgetTree* Tree;

		template <typename T>
		T* Make(FName Name = NAME_None, UClass* Class = T::StaticClass()) const
		{
			T* Widget = Tree->ConstructWidget<T>(Class, Name);
			Widget->bIsVariable = !Name.IsNone();
			// A widget of another blueprint doesn't come with the classes set on that blueprint's defaults after it
			// was compiled (its slot and tooltip classes): give them to it.
			if (const UObject* Defaults = Class->GetDefaultObject(); Class->ClassGeneratedBy)
			{
				for (TFieldIterator<FClassProperty> Property(Class); Property; ++Property)
				{
					if (!Property->GetObjectPropertyValue_InContainer(Widget))
					{
						Property->SetObjectPropertyValue_InContainer(Widget, Property->GetObjectPropertyValue_InContainer(Defaults));
					}
				}
			}
			return Widget;
		}

		UNexusTextBlock* Text(FName Name, const TCHAR* Value, ENexusTextRole Role) const
		{
			UNexusTextBlock* Widget = Make<UNexusTextBlock>(Name);
			Widget->Role = Role;
			Widget->SetText(FText::FromString(Value));
			return Widget;
		}

		UNexusImage* Image(ENexusBrush Picture, FName Name = NAME_None) const
		{
			UNexusImage* Widget = Make<UNexusImage>(Name);
			Widget->Picture = Picture;
			Widget->SetVisibility(ESlateVisibility::HitTestInvisible);
			return Widget;
		}

		/** A layer that the widget's code shows and hides (hover, selection, refusal). */
		UNexusImage* Layer(FName Name, ENexusBrush Picture) const
		{
			UNexusImage* Widget = Image(Picture, Name);
			Widget->SetVisibility(ESlateVisibility::Collapsed);
			return Widget;
		}

		UNexusBorder* Border(ENexusBrush Picture, float Padding, FName Name = NAME_None) const
		{
			UNexusBorder* Widget = Make<UNexusBorder>(Name);
			Widget->Picture = Picture;
			Widget->SetPadding(FMargin(Padding));
			return Widget;
		}

		UNexusButton* Button(FName Name, const TCHAR* Label, ENexusButtonVariant Variant, FName LabelName = NAME_None) const
		{
			UNexusButton* Widget = Make<UNexusButton>(Name);
			Widget->Variant = Variant;
			if (Label)
			{
				UNexusTextBlock* LabelText = Text(LabelName, Label, Variant == ENexusButtonVariant::Nav ? ENexusTextRole::Nav : Variant == ENexusButtonVariant::Hero ? ENexusTextRole::HeroButton : ENexusTextRole::Button);
				if (UButtonSlot* Slot = Cast<UButtonSlot>(Widget->AddChild(LabelText)))
				{
					Slot->SetHorizontalAlignment(HAlign_Center);
					Slot->SetVerticalAlignment(VAlign_Center);
				}
			}
			return Widget;
		}

		USizeBox* Sized(UWidget* Content, float Width, float Height) const
		{
			USizeBox* Box = Make<USizeBox>();
			if (Width > 0.0f)
			{
				Box->SetWidthOverride(Width);
			}
			if (Height > 0.0f)
			{
				Box->SetHeightOverride(Height);
			}
			Box->AddChild(Content);
			return Box;
		}

		/** A line that fades at both ends. */
		USizeBox* Divider() const
		{
			return Sized(Image(ENexusBrush::Divider), 0.0f, 2.0f);
		}

		static UVerticalBoxSlot* AddRow(UVerticalBox* Box, UWidget* Child, float Bottom = 0.0f, bool bFill = false)
		{
			UVerticalBoxSlot* Slot = Box->AddChildToVerticalBox(Child);
			Slot->SetPadding(FMargin(0.0f, 0.0f, 0.0f, Bottom));
			Slot->SetHorizontalAlignment(HAlign_Fill);
			if (bFill)
			{
				Slot->SetSize(FSlateChildSize(ESlateSizeRule::Fill));
			}
			return Slot;
		}

		static UHorizontalBoxSlot* AddColumn(UHorizontalBox* Box, UWidget* Child, float Right = 0.0f, bool bFill = false, EVerticalAlignment Align = VAlign_Center)
		{
			UHorizontalBoxSlot* Slot = Box->AddChildToHorizontalBox(Child);
			Slot->SetPadding(FMargin(0.0f, 0.0f, Right, 0.0f));
			Slot->SetVerticalAlignment(Align);
			if (bFill)
			{
				Slot->SetSize(FSlateChildSize(ESlateSizeRule::Fill));
			}
			return Slot;
		}

		static UOverlaySlot* AddLayer(UOverlay* Overlay, UWidget* Child, EHorizontalAlignment Horizontal = HAlign_Fill, EVerticalAlignment Vertical = VAlign_Fill, const FMargin& Padding = FMargin(0.0f))
		{
			UOverlaySlot* Slot = Overlay->AddChildToOverlay(Child);
			Slot->SetHorizontalAlignment(Horizontal);
			Slot->SetVerticalAlignment(Vertical);
			Slot->SetPadding(Padding);
			return Slot;
		}
	};

	UClass* LoadWidgetClass(const TCHAR* Name)
	{
		const FString ObjectPath = WidgetPath(Name) + TEXT(".") + Name;
		const UWidgetBlueprint* Blueprint = LoadObject<UWidgetBlueprint>(nullptr, *ObjectPath);
		if (!Blueprint)
		{
			UE_LOG(LogVaesenNexusUI, Error, TEXT("%s isn't available."), *ObjectPath);
		}
		return Blueprint ? Blueprint->GeneratedClass.Get() : nullptr;
	}

	/** Creates an empty widget blueprint, or null when the asset already exists. */
	UWidgetBlueprint* CreateBlueprint(const TCHAR* Name, UClass* ParentClass)
	{
		const FString PackagePath = WidgetPath(Name);
		if (AssetFileExists(PackagePath))
		{
			UE_LOG(LogVaesenNexusUI, Display, TEXT("%s already exists; leaving it alone."), *PackagePath);
			return nullptr;
		}

		UPackage* Package = CreatePackage(*PackagePath);
		UWidgetBlueprint* Blueprint = CastChecked<UWidgetBlueprint>(FKismetEditorUtilities::CreateBlueprint(
			ParentClass, Package, FName(Name), BPTYPE_Normal, UWidgetBlueprint::StaticClass(), UWidgetBlueprintGeneratedClass::StaticClass()));
		FAssetRegistryModule::AssetCreated(Blueprint);
		return Blueprint;
	}

	/** Sets an object or class property (by name, so protected ones too) on a class default object. */
	void SetDefault(UObject* Defaults, const TCHAR* PropertyName, UObject* Value)
	{
		if (FObjectPropertyBase* Property = FindFProperty<FObjectPropertyBase>(Defaults->GetClass(), PropertyName))
		{
			Property->SetObjectPropertyValue_InContainer(Defaults, Value);
		}
		else
		{
			UE_LOG(LogVaesenNexusUI, Warning, TEXT("%s has no property %s."), *Defaults->GetClass()->GetName(), PropertyName);
		}
	}

	bool Finish(UWidgetBlueprint* Blueprint, TArray<TPair<const TCHAR*, UObject*>> Defaults = {})
	{
		// Widgets made in code need the ID the designer would have given them; the compiler complains without.
		Blueprint->ForEachSourceWidget([Blueprint](const UWidget* Widget)
		{
			if (!Blueprint->WidgetVariableNameToGuidMap.Contains(Widget->GetFName()))
			{
				Blueprint->OnVariableAdded(Widget->GetFName());
			}
		});

		FBlueprintEditorUtils::MarkBlueprintAsStructurallyModified(Blueprint);
		FKismetEditorUtilities::CompileBlueprint(Blueprint);
		for (const TPair<const TCHAR*, UObject*>& Default : Defaults)
		{
			SetDefault(Blueprint->GeneratedClass->GetDefaultObject(), Default.Key, Default.Value);
		}
		if (Blueprint->Status == BS_Error)
		{
			UE_LOG(LogVaesenNexusUI, Error, TEXT("%s failed to compile."), *Blueprint->GetPathName());
		}
		return Save(Blueprint);
	}

	/** The picture of an item in a slot: as large as fits, never stretched out of shape. */
	UScaleBox* Thumbnail(const FBuilder& Build, float Size)
	{
		UImage* Picture = Build.Make<UImage>(TEXT("ThumbnailImage"));
		Picture->SetDesiredSizeOverride(FVector2D(Size, Size));
		UScaleBox* Fit = Build.Make<UScaleBox>();
		Fit->SetStretch(EStretch::ScaleToFit);
		Fit->AddChild(Picture);
		return Fit;
	}

	void CreateItemTooltip()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_ItemTooltip"), UVaesenItemTooltipWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UOverlay* Layers = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Build.Sized(Layers, 320.0f, 0.0f);
		FBuilder::AddLayer(Layers, Build.Image(ENexusBrush::PanelBackground));
		UNexusBorder* Frame = Build.Border(ENexusBrush::InsetFrame, 16.0f);
		FBuilder::AddLayer(Layers, Frame);

		UVerticalBox* Content = Build.Make<UVerticalBox>();
		Frame->SetContent(Content);
		FBuilder::AddRow(Content, Build.Text(TEXT("NameText"), TEXT("Item"), ENexusTextRole::Heading), 0.0f);
		FBuilder::AddRow(Content, Build.Text(TEXT("CategoryText"), TEXT("Category"), ENexusTextRole::Muted), 8.0f);
		UNexusTextBlock* Description = Build.Text(TEXT("DescriptionText"), TEXT("Description"), ENexusTextRole::Body);
		Description->SetAutoWrapText(true);
		FBuilder::AddRow(Content, Description, 8.0f);
		UNexusTextBlock* Stats = Build.Text(TEXT("StatsText"), TEXT("Weight"), ENexusTextRole::Muted);
		Stats->SetAutoWrapText(true);
		FBuilder::AddRow(Content, Stats);

		Finish(Blueprint);
	}

	void CreateInventorySlot()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_InventorySlot"), UVaesenInventorySlotWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		// Background, the item, what marks it, then the count: nothing is baked into the pictures.
		UOverlay* Layers = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Build.Sized(Layers, SlotWidth, SlotHeight);

		UNexusImage* Background = Build.Image(ENexusBrush::SlotEmpty);
		// The background is what the mouse hits: clicks, drags and drops land on the slot through it.
		Background->SetVisibility(ESlateVisibility::Visible);
		FBuilder::AddLayer(Layers, Background);
		FBuilder::AddLayer(Layers, Thumbnail(Build, 96.0f), HAlign_Fill, VAlign_Fill, FMargin(10.0f));

		UNexusTextBlock* Name = Build.Text(TEXT("NameText"), TEXT("Item"), ENexusTextRole::Small);
		Name->SetAutoWrapText(true);
		Name->SetJustification(ETextJustify::Center);
		FBuilder::AddLayer(Layers, Name, HAlign_Fill, VAlign_Center, FMargin(8.0f));

		FBuilder::AddLayer(Layers, Build.Layer(TEXT("HoverBorder"), ENexusBrush::SlotHover));
		FBuilder::AddLayer(Layers, Build.Layer(TEXT("SelectionBorder"), ENexusBrush::SlotSelected));
		FBuilder::AddLayer(Layers, Build.Text(TEXT("QuantityText"), TEXT("2"), ENexusTextRole::Small), HAlign_Right, VAlign_Bottom, FMargin(0.0f, 0.0f, 9.0f, 5.0f));

		Finish(Blueprint, { { TEXT("TooltipClass"), LoadWidgetClass(TEXT("WBP_Nexus_ItemTooltip")) } });
	}

	/** A small slot (equipment, quick slots): background, a label in the corner, the item, hover and refusal. */
	UOverlay* SmallSlotLayers(const FBuilder& Build, UWidgetBlueprint* Blueprint, FName LabelName, const TCHAR* LabelSample)
	{
		UOverlay* Layers = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Build.Sized(Layers, SmallSlot, SmallSlot);

		UNexusImage* Background = Build.Image(ENexusBrush::SlotEmpty);
		Background->SetVisibility(ESlateVisibility::Visible);
		FBuilder::AddLayer(Layers, Background);
		FBuilder::AddLayer(Layers, Thumbnail(Build, 56.0f), HAlign_Fill, VAlign_Fill, FMargin(8.0f, 16.0f, 8.0f, 6.0f));
		UNexusTextBlock* Label = Build.Text(LabelName, LabelSample, ENexusTextRole::Caption);
		Label->SetAutoWrapText(true);
		FBuilder::AddLayer(Layers, Label, HAlign_Fill, VAlign_Top, FMargin(6.0f, 3.0f, 4.0f, 0.0f));

		UNexusTextBlock* Name = Build.Text(TEXT("NameText"), TEXT("Item"), ENexusTextRole::Caption);
		Name->SetAutoWrapText(true);
		Name->SetJustification(ETextJustify::Center);
		FBuilder::AddLayer(Layers, Name, HAlign_Fill, VAlign_Center, FMargin(4.0f, 12.0f, 4.0f, 0.0f));

		FBuilder::AddLayer(Layers, Build.Layer(TEXT("HoverBorder"), ENexusBrush::SlotHover));
		FBuilder::AddLayer(Layers, Build.Layer(TEXT("RefusedBorder"), ENexusBrush::SlotRefused));
		return Layers;
	}

	void CreateEquipmentSlot()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_EquipmentSlot"), UVaesenEquipmentSlotWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };
		SmallSlotLayers(Build, Blueprint, TEXT("SlotLabelText"), TEXT("Head"));
		Finish(Blueprint, { { TEXT("TooltipClass"), LoadWidgetClass(TEXT("WBP_Nexus_ItemTooltip")) } });
	}

	void CreateQuickSlot()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_QuickSlot"), UVaesenQuickSlotWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };
		UOverlay* Layers = SmallSlotLayers(Build, Blueprint, TEXT("KeyText"), TEXT("1"));
		FBuilder::AddLayer(Layers, Build.Text(TEXT("CountText"), TEXT("3"), ENexusTextRole::Small), HAlign_Right, VAlign_Bottom, FMargin(0.0f, 0.0f, 6.0f, 3.0f));
		Finish(Blueprint, { { TEXT("TooltipClass"), LoadWidgetClass(TEXT("WBP_Nexus_ItemTooltip")) } });
	}

	void CreateQuickBar()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_QuickBar"), UVaesenQuickBarWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };
		Blueprint->WidgetTree->RootWidget = Build.Make<UHorizontalBox>(TEXT("SlotRow"));
		Finish(Blueprint, { { TEXT("SlotWidgetClass"), LoadWidgetClass(TEXT("WBP_Nexus_QuickSlot")) } });
	}

	void CreateEquipmentPanel()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_EquipmentPanel"), UVaesenEquipmentPanelWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		// The paper doll: armor slots | the live character in a dark well | the other slots.
		UHorizontalBox* Doll = Build.Make<UHorizontalBox>();
		Blueprint->WidgetTree->RootWidget = Doll;

		FBuilder::AddColumn(Doll, Build.Make<UVerticalBox>(TEXT("LeftSlots")), 10.0f);
		UNexusBorder* Well = Build.Border(ENexusBrush::Well, 0.0f);
		// The character is drawn on black: its edges are faded into the panel.
		UOverlay* Preview = Build.Make<UOverlay>();
		FBuilder::AddLayer(Preview, Build.Make<UImage>(TEXT("PreviewImage")));
		FBuilder::AddLayer(Preview, Build.Image(ENexusBrush::Vignette));
		Well->SetContent(Preview);
		FBuilder::AddColumn(Doll, Build.Sized(Well, 0.0f, 5.0f * SmallSlot + 4.0f * 6.0f), 10.0f, true);
		FBuilder::AddColumn(Doll, Build.Make<UVerticalBox>(TEXT("RightSlots")));

		Finish(Blueprint, { { TEXT("SlotWidgetClass"), LoadWidgetClass(TEXT("WBP_Nexus_EquipmentSlot")) } });
	}

	void CreateCharacterSummary()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_CharacterSummary"), UVaesenCharacterSummaryWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UVerticalBox* Content = Build.Make<UVerticalBox>();
		Blueprint->WidgetTree->RootWidget = Content;
		UNexusTextBlock* Name = Build.Text(TEXT("NameText"), TEXT("Name"), ENexusTextRole::Heading);
		Name->SetAutoWrapText(true);
		FBuilder::AddRow(Content, Name, 6.0f);
		FBuilder::AddRow(Content, Build.Divider(), 10.0f);
		FBuilder::AddRow(Content, Build.Make<UVerticalBox>(TEXT("AttributesBox")));

		Finish(Blueprint);
	}

	/** One inventory. The player's has the category tabs; a container's doesn't. */
	void CreateInventoryPanel(const TCHAR* Name, bool bTabs)
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(Name, UVaesenInventoryPanelWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UVerticalBox* Content = Build.Make<UVerticalBox>();
		Blueprint->WidgetTree->RootWidget = Content;

		// The name, and how full and how heavy it is.
		UHorizontalBox* Header = Build.Make<UHorizontalBox>();
		FBuilder::AddColumn(Header, Build.Text(TEXT("TitleText"), TEXT("Inventory"), bTabs ? ENexusTextRole::Title : ENexusTextRole::Heading), 0.0f, true, VAlign_Bottom);
		FBuilder::AddColumn(Header, Build.Text(TEXT("CapacityText"), TEXT("0 / 20"), ENexusTextRole::Muted), 0.0f, false, VAlign_Bottom)->SetPadding(FMargin(0.0f, 0.0f, 18.0f, 4.0f));
		FBuilder::AddColumn(Header, Build.Text(TEXT("WeightText"), TEXT("0 kg"), ENexusTextRole::Value), 0.0f, false, VAlign_Bottom)->SetPadding(FMargin(0.0f, 0.0f, 0.0f, 4.0f));
		FBuilder::AddRow(Content, Header, 12.0f);
		FBuilder::AddRow(Content, Build.Divider(), 16.0f);

		if (bTabs)
		{
			UHorizontalBox* Tabs = Build.Make<UHorizontalBox>();
			const TPair<const TCHAR*, const TCHAR*> Filters[] = {
				{ TEXT("FilterAllButton"), TEXT("All") }, { TEXT("FilterEquipmentButton"), TEXT("Equipment") },
				{ TEXT("FilterConsumablesButton"), TEXT("Consumables") }, { TEXT("FilterMaterialsButton"), TEXT("Materials") },
				{ TEXT("FilterQuestButton"), TEXT("Quest") }
			};
			for (const TPair<const TCHAR*, const TCHAR*>& Filter : Filters)
			{
				UNexusButton* Tab = Build.Button(Filter.Key, Filter.Value, ENexusButtonVariant::Tab);
				// As wide as the grid's columns, so the row of tabs lines up with the slots under it.
				USizeBox* TabSize = Build.Make<USizeBox>();
				TabSize->SetMinDesiredWidth(SlotWidth);
				TabSize->SetHeightOverride(40.0f);
				TabSize->AddChild(Tab);
				FBuilder::AddColumn(Tabs, TabSize, SlotGap);
			}
			FBuilder::AddRow(Content, Tabs, 18.0f);
		}

		// As many slots per row as fit: six at 1920x1080, fewer in a narrow window; it scrolls when there are more.
		UScrollBox* Scroll = Build.Make<UScrollBox>();
		UWrapBox* Wrap = Build.Make<UWrapBox>(TEXT("SlotWrap"));
		Wrap->SetInnerSlotPadding(FVector2D(SlotGap, SlotGap));
		Scroll->AddChild(Wrap);
		UNexusTextBlock* Empty = Build.Text(TEXT("EmptyText"), TEXT("Nothing of this kind."), ENexusTextRole::Muted);
		Empty->SetVisibility(ESlateVisibility::Collapsed);
		Scroll->AddChild(Empty);
		FBuilder::AddRow(Content, Scroll, 0.0f, true);

		Finish(Blueprint, { { TEXT("SlotWidgetClass"), LoadWidgetClass(TEXT("WBP_Nexus_InventorySlot")) } });
	}

	void CreateItemDetails()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_ItemDetails"), UVaesenItemDetailsWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UNexusBorder* Frame = Build.Border(ENexusBrush::PanelFrame, 28.0f);
		Blueprint->WidgetTree->RootWidget = Frame;
		UOverlay* Layers = Build.Make<UOverlay>();
		Frame->SetContent(Layers);

		UNexusTextBlock* Empty = Build.Text(TEXT("EmptyText"), TEXT("Select an item to see what it is."), ENexusTextRole::Muted);
		Empty->SetAutoWrapText(true);
		Empty->SetJustification(ETextJustify::Center);
		FBuilder::AddLayer(Layers, Empty, HAlign_Fill, VAlign_Center);

		UVerticalBox* Content = Build.Make<UVerticalBox>(TEXT("ItemContent"));
		FBuilder::AddLayer(Layers, Content);

		UNexusTextBlock* Name = Build.Text(TEXT("NameText"), TEXT("Item"), ENexusTextRole::Heading);
		Name->SetAutoWrapText(true);
		FBuilder::AddRow(Content, Name, 0.0f);
		FBuilder::AddRow(Content, Build.Text(TEXT("TypeText"), TEXT("Kind"), ENexusTextRole::Muted), 10.0f);
		FBuilder::AddRow(Content, Build.Divider(), 14.0f);

		// The picture at its own size (item thumbnails are small); it is never blown up.
		UImage* Preview = Build.Make<UImage>(TEXT("PreviewImage"));
		Preview->SetDesiredSizeOverride(FVector2D(160.0f, 160.0f));
		UNexusBorder* Well = Build.Border(ENexusBrush::Well, 12.0f);
		Well->SetHorizontalAlignment(HAlign_Center);
		Well->SetVerticalAlignment(VAlign_Center);
		Well->SetContent(Preview);
		FBuilder::AddRow(Content, Well, 14.0f);

		FBuilder::AddRow(Content, Build.Make<UVerticalBox>(TEXT("StatsBox")), 14.0f);

		UNexusTextBlock* Description = Build.Text(TEXT("DescriptionText"), TEXT("Description"), ENexusTextRole::Body);
		Description->SetAutoWrapText(true);
		UScrollBox* DescriptionScroll = Build.Make<UScrollBox>();
		DescriptionScroll->AddChild(Description);
		FBuilder::AddRow(Content, DescriptionScroll, 14.0f, true);

		UHorizontalBox* Actions = Build.Make<UHorizontalBox>();
		FBuilder::AddColumn(Actions, Build.Button(TEXT("UseButton"), TEXT("Use"), ENexusButtonVariant::Primary, TEXT("UseButtonText")), 10.0f, true, VAlign_Fill);
		FBuilder::AddColumn(Actions, Build.Button(TEXT("DropButton"), TEXT("Drop"), ENexusButtonVariant::Secondary), 0.0f, true, VAlign_Fill);
		FBuilder::AddRow(Content, Build.Sized(Actions, 0.0f, 42.0f));

		Finish(Blueprint);
	}

	void CreateInventoryPage()
	{
		UClass* PanelClass = LoadWidgetClass(TEXT("WBP_Nexus_InventoryPanel"));
		UClass* ContainerClass = LoadWidgetClass(TEXT("WBP_Nexus_ContainerPanel"));
		UClass* EquipmentClass = LoadWidgetClass(TEXT("WBP_Nexus_EquipmentPanel"));
		UClass* SummaryClass = LoadWidgetClass(TEXT("WBP_Nexus_CharacterSummary"));
		UClass* DetailsClass = LoadWidgetClass(TEXT("WBP_Nexus_ItemDetails"));
		UClass* QuickBarClass = LoadWidgetClass(TEXT("WBP_Nexus_QuickBar"));
		if (!PanelClass || !ContainerClass || !EquipmentClass || !SummaryClass || !DetailsClass || !QuickBarClass)
		{
			return;
		}
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_InventoryPage"), UVaesenInventoryScreenWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		// Fills the page and takes the mouse, so an item dropped outside the panels lands here (on the ground).
		UBorder* Ground = Build.Make<UBorder>(TEXT("Ground"));
		Ground->bIsVariable = false;
		Ground->SetBrushColor(FLinearColor::Transparent);
		Ground->SetPadding(FMargin(0.0f));
		Ground->SetVisibility(ESlateVisibility::Visible);
		Blueprint->WidgetTree->RootWidget = Ground;

		UVerticalBox* Page = Build.Make<UVerticalBox>();
		Ground->SetContent(Page);

		UHorizontalBox* Columns = Build.Make<UHorizontalBox>();
		FBuilder::AddRow(Page, Columns, 0.0f, true)->SetPadding(FMargin(PagePadding, PagePadding, PagePadding, 0.0f));

		// Left: the character, what they wear, and what they are.
		UOverlay* LeftLayers = Build.Make<UOverlay>();
		FBuilder::AddLayer(LeftLayers, Build.Image(ENexusBrush::PanelBackground));
		UNexusBorder* LeftFrame = Build.Border(ENexusBrush::PanelFrame, 20.0f);
		FBuilder::AddLayer(LeftLayers, LeftFrame);
		UVerticalBox* Left = Build.Make<UVerticalBox>();
		LeftFrame->SetContent(Left);
		FBuilder::AddRow(Left, Build.Make<UVaesenEquipmentPanelWidget>(TEXT("EquipmentPanel"), EquipmentClass), 18.0f);
		FBuilder::AddRow(Left, Build.Make<UVaesenCharacterSummaryWidget>(TEXT("CharacterSummary"), SummaryClass))->SetPadding(FMargin(8.0f, 0.0f));
		FBuilder::AddColumn(Columns, Build.Sized(LeftLayers, LeftWidth, 0.0f), Gap, false, VAlign_Fill);

		// The window: the inventory, and beside it the selected item (or the container being looted).
		UNexusPanel* Window = Build.Make<UNexusPanel>();
		Window->Padding = FMargin(32.0f, 30.0f);
		// With the frame's one ornament on its top edge.
		UOverlay* WindowLayers = Build.Make<UOverlay>();
		FBuilder::AddLayer(WindowLayers, Window);
		FBuilder::AddLayer(WindowLayers, Build.Sized(Build.Image(ENexusBrush::Ornament), 160.0f, 16.0f), HAlign_Center, VAlign_Top, FMargin(0.0f, -7.0f, 0.0f, 0.0f));
		FBuilder::AddColumn(Columns, WindowLayers, 0.0f, true, VAlign_Fill);
		UHorizontalBox* Inside = Build.Make<UHorizontalBox>();
		Window->AddChild(Inside);

		UVerticalBox* Centre = Build.Make<UVerticalBox>();
		FBuilder::AddRow(Centre, Build.Make<UVaesenInventoryPanelWidget>(TEXT("PlayerPanel"), PanelClass), 14.0f, true);
		FBuilder::AddRow(Centre, Build.Divider(), 12.0f);
		UHorizontalBox* QuickRow = Build.Make<UHorizontalBox>();
		FBuilder::AddColumn(QuickRow, Build.Text(NAME_None, TEXT("Quick slots"), ENexusTextRole::Muted), 16.0f);
		FBuilder::AddColumn(QuickRow, Build.Make<UVaesenQuickBarWidget>(TEXT("QuickBar"), QuickBarClass));
		FBuilder::AddRow(Centre, QuickRow);
		FBuilder::AddColumn(Inside, Centre, Gap, true, VAlign_Fill);

		UVerticalBox* Right = Build.Make<UVerticalBox>();
		UVaesenInventoryPanelWidget* Container = Build.Make<UVaesenInventoryPanelWidget>(TEXT("ContainerPanel"), ContainerClass);
		Container->SetVisibility(ESlateVisibility::Collapsed);
		FBuilder::AddRow(Right, Container, 0.0f, true);
		FBuilder::AddRow(Right, Build.Make<UVaesenItemDetailsWidget>(TEXT("ItemDetails"), DetailsClass), 0.0f, true);
		FBuilder::AddColumn(Inside, Build.Sized(Right, RightWidth, 0.0f), 0.0f, false, VAlign_Fill);

		// The keys, at the foot of the page.
		UHorizontalBox* Hints = Build.Make<UHorizontalBox>();
		FBuilder::AddColumn(Hints, Build.Make<USpacer>(), 0.0f, true);
		const TPair<const TCHAR*, const TCHAR*> Keys[] = {
			{ TEXT("E"), TEXT("Use") }, { TEXT("X"), TEXT("Drop") }, { TEXT("Shift"), TEXT("Transfer") }, { TEXT("Ctrl"), TEXT("Split") }, { TEXT("I"), TEXT("Close") }
		};
		for (const TPair<const TCHAR*, const TCHAR*>& Key : Keys)
		{
			UNexusKeyHint* Hint = Build.Make<UNexusKeyHint>();
			Hint->Key = FText::FromString(Key.Key);
			Hint->Label = FText::FromString(Key.Value);
			FBuilder::AddColumn(Hints, Hint)->SetPadding(FMargin(36.0f, 0.0f, 0.0f, 0.0f));
		}
		FBuilder::AddRow(Page, Build.Sized(Hints, 0.0f, FooterHeight))->SetPadding(FMargin(PagePadding, 0.0f));

		Finish(Blueprint);
	}

	void CreateGameMenu()
	{
		UClass* InventoryClass = LoadWidgetClass(TEXT("WBP_Nexus_InventoryPage"));
		if (!InventoryClass)
		{
			return;
		}
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_GameMenu"), UVaesenGameMenuWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UOverlay* Root = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Root;
		FBuilder::AddLayer(Root, Build.Image(ENexusBrush::Backdrop));

		UVerticalBox* Screen = Build.Make<UVerticalBox>();
		FBuilder::AddLayer(Root, Screen);

		// The top bar: the name, the pages, the cross.
		UOverlay* Header = Build.Make<UOverlay>();
		FBuilder::AddLayer(Header, Build.Image(ENexusBrush::Header));
		FBuilder::AddLayer(Header, Build.Divider(), HAlign_Fill, VAlign_Bottom);
		UHorizontalBox* Bar = Build.Make<UHorizontalBox>();
		FBuilder::AddLayer(Header, Bar, HAlign_Fill, VAlign_Fill, FMargin(60.0f, 0.0f, PagePadding, 0.0f));
		FBuilder::AddColumn(Bar, Build.Text(TEXT("BrandText"), TEXT("NEXUS"), ENexusTextRole::Brand), 110.0f);
		const TPair<const TCHAR*, const TCHAR*> Pages[] = {
			{ TEXT("CharacterTab"), TEXT("Character") }, { TEXT("InventoryTab"), TEXT("Inventory") }, { TEXT("JournalTab"), TEXT("Journal") },
			{ TEXT("MapTab"), TEXT("Map") }, { TEXT("CompanyTab"), TEXT("Company") }, { TEXT("SettingsTab"), TEXT("Settings") }
		};
		for (const TPair<const TCHAR*, const TCHAR*>& Page : Pages)
		{
			// Each as wide as the underline picture is drawn, so the diamond keeps its shape.
			FBuilder::AddColumn(Bar, Build.Sized(Build.Button(Page.Key, Page.Value, ENexusButtonVariant::Nav), 180.0f, HeaderHeight), 0.0f, false, VAlign_Fill);
		}
		FBuilder::AddColumn(Bar, Build.Make<USpacer>(), 0.0f, true);
		FBuilder::AddColumn(Bar, Build.Sized(Build.Button(TEXT("CloseButton"), nullptr, ENexusButtonVariant::Close), 40.0f, 40.0f));
		FBuilder::AddRow(Screen, Build.Sized(Header, 0.0f, HeaderHeight));

		UWidgetSwitcher* Switcher = Build.Make<UWidgetSwitcher>(TEXT("PageSwitcher"));
		Switcher->AddChild(Build.Make<UVaesenInventoryScreenWidget>(TEXT("InventoryPage"), InventoryClass));
		FBuilder::AddRow(Screen, Switcher, 0.0f, true);

		Finish(Blueprint);
	}
}

namespace VaesenNexusUI
{
	/** The box over the login screen while logging in: what is happening, and Cancel. */
	/** The ornate gilt button, one for every screen: its layers over each other inside a button that draws nothing. */
	void CreateOrnateButton()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_VaesenButton"), UVaesenOrnateButton::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };
		USizeBox* Size = Build.Make<USizeBox>(TEXT("Size"));
		Blueprint->WidgetTree->RootWidget = Size;
		UButton* Button = Build.Make<UButton>(TEXT("Btn_Action"));
		Size->AddChild(Button);
		UScaleBox* Scale = Build.Make<UScaleBox>();
		Scale->SetStretch(EStretch::ScaleToFit);
		if (UButtonSlot* Slot = Cast<UButtonSlot>(Button->AddChild(Scale)))
		{
			Slot->SetPadding(FMargin(0.0f));
			Slot->SetHorizontalAlignment(HAlign_Fill);
			Slot->SetVerticalAlignment(VAlign_Fill);
		}
		Scale->SetVisibility(ESlateVisibility::HitTestInvisible);
		USizeBox* Native = Build.Make<USizeBox>(TEXT("NativeSize"));
		Scale->AddChild(Native);
		UOverlay* Layers = Build.Make<UOverlay>();
		Native->AddChild(Layers);
		FBuilder::AddLayer(Layers, Build.Make<UImage>(TEXT("Img_Plate")));
		FBuilder::AddLayer(Layers, Build.Make<UImage>(TEXT("Img_Frame")));
		// The light lies on the top and bottom edges and reaches a little outside the button.
		FBuilder::AddLayer(Layers, Build.Make<UImage>(TEXT("Img_GlowTop")), HAlign_Fill, VAlign_Top);
		FBuilder::AddLayer(Layers, Build.Make<UImage>(TEXT("Img_GlowBottom")), HAlign_Fill, VAlign_Bottom);
		UTextBlock* Label = Build.Make<UTextBlock>(TEXT("Txt_Label"));
		Label->SetText(FText::FromString(TEXT("BUTTON")));
		FBuilder::AddLayer(Layers, Label, HAlign_Center, VAlign_Center);
		Finish(Blueprint);
	}

	void CreateLoginProgress()
	{
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_LoginProgress"), UVaesenLoginProgressWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		// Over the whole screen, so the form under it can't be pressed.
		UOverlay* Root = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Root;
		UNexusImage* Shade = Build.Image(ENexusBrush::Backdrop);
		Shade->SetVisibility(ESlateVisibility::Visible);
		Shade->SetRenderOpacity(0.7f);
		FBuilder::AddLayer(Root, Shade);

		UNexusPanel* Panel = Build.Make<UNexusPanel>();
		Panel->Padding = FMargin(36.0f, 30.0f);
		UVerticalBox* Content = Build.Make<UVerticalBox>();
		Panel->AddChild(Content);
		UNexusTextBlock* Message = Build.Text(TEXT("MessageText"), TEXT("Connecting..."), ENexusTextRole::Body);
		Message->SetAutoWrapText(true);
		Message->SetJustification(ETextJustify::Center);
		FBuilder::AddRow(Content, Message, 24.0f);
		if (UVerticalBoxSlot* Slot = FBuilder::AddRow(Content, Build.Sized(Build.Button(TEXT("CancelButton"), TEXT("Cancel"), ENexusButtonVariant::Secondary), 180.0f, 44.0f)))
		{
			Slot->SetHorizontalAlignment(HAlign_Center);
		}
		FBuilder::AddLayer(Root, Build.Sized(Panel, 460.0f, 0.0f), HAlign_Center, VAlign_Center);

		Finish(Blueprint);
	}

	/** The login screen: the picture, the logo and its line, and the form. */
	void CreateLogin()
	{
		UClass* ProgressClass = LoadWidgetClass(TEXT("WBP_Nexus_LoginProgress"));
		if (!ProgressClass)
		{
			return;
		}
		UWidgetBlueprint* Blueprint = CreateBlueprint(TEXT("WBP_Nexus_Login"), UVaesenLoginWidget::StaticClass());
		if (!Blueprint)
		{
			return;
		}
		const FBuilder Build{ Blueprint->WidgetTree };

		UOverlay* Root = Build.Make<UOverlay>();
		Blueprint->WidgetTree->RootWidget = Root;

		// The picture fills the screen whatever its shape, cut at the sides or top and bottom rather than stretched.
		UScaleBox* Fill = Build.Make<UScaleBox>();
		Fill->SetStretch(EStretch::ScaleToFill);
		Fill->AddChild(Build.Image(ENexusBrush::LoginBackground));
		FBuilder::AddLayer(Root, Fill);
		// Darkened a little, so the logo and the form stand clear of it.
		UNexusImage* Shade = Build.Image(ENexusBrush::Backdrop);
		Shade->SetRenderOpacity(0.38f);
		FBuilder::AddLayer(Root, Shade);

		UVerticalBox* Column = Build.Make<UVerticalBox>();
		FBuilder::AddLayer(Root, Column, HAlign_Center, VAlign_Center);
		const auto Centered = [](UVerticalBoxSlot* Slot)
		{
			if (Slot)
			{
				Slot->SetHorizontalAlignment(HAlign_Center);
			}
		};

		Centered(FBuilder::AddRow(Column, Build.Text(NAME_None, TEXT("NORSE GAMES"), ENexusTextRole::Brand), 4.0f));
		// The logo is three wide to one high.
		Centered(FBuilder::AddRow(Column, Build.Sized(Build.Image(ENexusBrush::Logo), 780.0f, 260.0f), 6.0f));
		Centered(FBuilder::AddRow(Column, Build.Text(NAME_None, TEXT("In the darkness of Scandinavia, they linger\u2026"), ENexusTextRole::Tagline), 44.0f));

		UNexusPanel* Panel = Build.Make<UNexusPanel>();
		Panel->Padding = FMargin(40.0f, 34.0f);
		UVerticalBox* Form = Build.Make<UVerticalBox>();
		Panel->AddChild(Form);
		const auto Field = [&Build, Form](FName Name, const TCHAR* Label, bool bPassword, float Below)
		{
			FBuilder::AddRow(Form, Build.Text(NAME_None, Label, ENexusTextRole::Muted), 6.0f);
			UNexusEditableTextBox* Box = Build.Make<UNexusEditableTextBox>(Name);
			Box->SetIsPassword(bPassword);
			FBuilder::AddRow(Form, Build.Sized(Box, 0.0f, 48.0f), Below);
		};
		Field(TEXT("UsernameTextBox"), TEXT("Username or email"), false, 18.0f);
		Field(TEXT("PasswordTextBox"), TEXT("Password"), true, 28.0f);
		UVaesenOrnateButton* Login = Build.Make<UVaesenOrnateButton>(TEXT("LoginOrnateButton"), LoadWidgetClass(TEXT("WBP_VaesenButton")));
		Login->ButtonText = FText::FromString(TEXT("LOGIN"));
		Login->ButtonWidth = 400.0f;
		Login->ButtonHeight = 72.0f;
		FBuilder::AddRow(Form, Login, 16.0f);
		UNexusTextBlock* Status = Build.Text(TEXT("StatusText"), TEXT(""), ENexusTextRole::Muted);
		Status->SetAutoWrapText(true);
		Status->SetJustification(ETextJustify::Center);
		FBuilder::AddRow(Form, Status);
		Centered(FBuilder::AddRow(Column, Build.Sized(Panel, 480.0f, 0.0f)));

		UVaesenLoginProgressWidget* Progress = Build.Make<UVaesenLoginProgressWidget>(TEXT("LoginProgress"), ProgressClass);
		Progress->SetVisibility(ESlateVisibility::Collapsed);
		FBuilder::AddLayer(Root, Progress);

		Finish(Blueprint);
	}
}

UVaesenCreateNexusUICommandlet::UVaesenCreateNexusUICommandlet()
{
	IsClient = false;
	IsEditor = true;
	IsServer = false;
	LogToConsole = true;
}

int32 UVaesenCreateNexusUICommandlet::Main(const FString& Params)
{
	using namespace VaesenNexusUI;

	const bool bReplaceTheme = FParse::Param(*Params, TEXT("ReplaceTheme"));
	const bool bReplace = bReplaceTheme || FParse::Param(*Params, TEXT("Replace"));

	// In the order they are made: each is used by the ones after it.
	const TCHAR* Widgets[] = {
		TEXT("WBP_Nexus_ItemTooltip"), TEXT("WBP_Nexus_InventorySlot"), TEXT("WBP_Nexus_EquipmentSlot"), TEXT("WBP_Nexus_QuickSlot"),
		TEXT("WBP_Nexus_QuickBar"), TEXT("WBP_Nexus_EquipmentPanel"), TEXT("WBP_Nexus_CharacterSummary"), TEXT("WBP_Nexus_InventoryPanel"),
		TEXT("WBP_Nexus_ContainerPanel"), TEXT("WBP_Nexus_ItemDetails"), TEXT("WBP_Nexus_InventoryPage"), TEXT("WBP_Nexus_GameMenu"),
		TEXT("WBP_VaesenButton"), TEXT("WBP_Nexus_LoginProgress"), TEXT("WBP_Nexus_Login")
	};
	if (bReplace)
	{
		for (const TCHAR* Widget : Widgets)
		{
			DeleteAssetFile(WidgetPath(Widget));
		}
	}
	if (bReplaceTheme)
	{
		DeleteAssetFile(ThemePath);
	}

	ImportTextures(bReplaceTheme);
	// The fonts are only made when missing: to make them anew, remove /Game/Nexus/UI/Fonts first.
	CreateFonts(false);
	CreateTheme();

	CreateItemTooltip();
	CreateInventorySlot();
	CreateEquipmentSlot();
	CreateQuickSlot();
	CreateQuickBar();
	CreateEquipmentPanel();
	CreateCharacterSummary();
	CreateInventoryPanel(TEXT("WBP_Nexus_InventoryPanel"), true);
	CreateInventoryPanel(TEXT("WBP_Nexus_ContainerPanel"), false);
	CreateItemDetails();
	CreateInventoryPage();
	CreateGameMenu();
	CreateOrnateButton();
	CreateLoginProgress();
	CreateLogin();
	return 0;
}
