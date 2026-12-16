#pragma once

#include "CoreMinimal.h"

class ACharacter;

/** A marker in the map: where it is, which way it faces, and the waypoint it is entered from. */
struct FVaesenNpcMarker
{
	FVector Location = FVector::ZeroVector;
	float Yaw = 0.0f;
	FName Node;
};

/**
 * Where NPCs can go in a map and how they walk there, read from the tags of the map's actors. No navigation mesh.
 *
 * - "place:<id>" is a marker; its "at:<id>" tag names the waypoint it is entered from.
 * - "way:<id>" is a waypoint, with a "to:<id>" tag for each waypoint it leads to.
 *
 * A map without waypoints is walked in straight lines, which does within a room.
 */
class VAESENGAME_API FVaesenNpcPaths
{
public:
	/** Reads the map anew. */
	void Read(const UWorld& World);

	void AddNode(FName Id, const FVector& Location, const TArray<FName>& LeadsTo);

	/** By its whole tag, "place:hub-library". Null where the map has none. */
	const FVaesenNpcMarker* FindMarker(FName Tag) const { return Markers.Find(Tag); }

	int32 NumMarkers() const { return Markers.Num(); }
	int32 NumNodes() const { return Nodes.Num(); }

	/** None where the map has no waypoints. */
	FName NearestNode(const FVector& Location) const;

	/** The waypoints to pass from one to another, both included; empty when there is no way. */
	TArray<FVector> FindWay(FName From, FName To) const;

	/** The points to pass from one spot to another, the last being To itself. Straight there where no waypoints help. */
	TArray<FVector> FindRoute(const FVector& From, const FVector& To) const;

	/** Moves Character along Route for this frame, dropping the points it has passed. Empty afterwards: it is there. */
	static void Follow(ACharacter& Character, TArray<FVector>& Route);

private:
	TMap<FName, FVaesenNpcMarker> Markers;
	TMap<FName, FVector> Nodes;
	TMap<FName, TArray<FName>> Links;
};
