#include "Npc/VaesenNpcPaths.h"

#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/Character.h"

void FVaesenNpcPaths::Read(const UWorld& World)
{
	Markers.Reset();
	Nodes.Reset();
	Links.Reset();
	for (TActorIterator<AActor> It(&World); It; ++It)
	{
		FName Place, Way, At;
		TArray<FName> To;
		for (const FName& Tag : It->Tags)
		{
			const FString Text = Tag.ToString();
			if (Text.StartsWith(TEXT("place:")))
			{
				Place = Tag;
			}
			else if (Text.StartsWith(TEXT("way:")))
			{
				Way = FName(*Text.RightChop(4));
			}
			else if (Text.StartsWith(TEXT("to:")))
			{
				To.Add(FName(*Text.RightChop(3)));
			}
			else if (Text.StartsWith(TEXT("at:")))
			{
				At = FName(*Text.RightChop(3));
			}
		}

		if (!Way.IsNone())
		{
			AddNode(Way, It->GetActorLocation(), To);
		}

		if (!Place.IsNone())
		{
			FVaesenNpcMarker& Marker = Markers.Add(Place);
			Marker.Location = It->GetActorLocation();
			Marker.Yaw = It->GetActorRotation().Yaw;
			Marker.Node = At;
		}
	}
}

void FVaesenNpcPaths::AddNode(FName Id, const FVector& Location, const TArray<FName>& LeadsTo)
{
	Nodes.Add(Id, Location);
	Links.Add(Id, LeadsTo);
}

FName FVaesenNpcPaths::NearestNode(const FVector& Location) const
{
	FName Best;
	double BestDistance = TNumericLimits<double>::Max();
	for (const TPair<FName, FVector>& Node : Nodes)
	{
		const double Distance = FVector::DistSquared2D(Node.Value, Location);
		if (Distance < BestDistance)
		{
			BestDistance = Distance;
			Best = Node.Key;
		}
	}

	return Best;
}

TArray<FVector> FVaesenNpcPaths::FindWay(FName From, FName To) const
{
	// The shortest way over the waypoints (Dijkstra; a village has a few dozen of them).
	TArray<FVector> Way;
	if (!Nodes.Contains(From) || !Nodes.Contains(To))
	{
		return Way;
	}

	TMap<FName, double> Cost;
	TMap<FName, FName> Before;
	TSet<FName> Done;
	Cost.Add(From, 0.0);
	while (true)
	{
		FName Current;
		double CurrentCost = TNumericLimits<double>::Max();
		for (const TPair<FName, double>& Known : Cost)
		{
			if (!Done.Contains(Known.Key) && Known.Value < CurrentCost)
			{
				Current = Known.Key;
				CurrentCost = Known.Value;
			}
		}

		if (Current.IsNone() || Current == To)
		{
			break;
		}

		Done.Add(Current);
		for (const FName& Next : Links.FindRef(Current))
		{
			if (const FVector* const At = Nodes.Find(Next))
			{
				const double Through = CurrentCost + FVector::Dist2D(Nodes[Current], *At);
				if (!Cost.Contains(Next) || Through < Cost[Next])
				{
					Cost.Add(Next, Through);
					Before.Add(Next, Current);
				}
			}
		}
	}

	if (From != To && !Before.Contains(To))
	{
		return Way;
	}

	for (FName Step = To; ; Step = Before[Step])
	{
		Way.Insert(Nodes[Step], 0);
		if (Step == From)
		{
			break;
		}
	}

	return Way;
}

TArray<FVector> FVaesenNpcPaths::FindRoute(const FVector& From, const FVector& To) const
{
	TArray<FVector> Route;
	const FName Start = NearestNode(From);
	const FName End = NearestNode(To);
	if (Start != End)
	{
		Route = FindWay(Start, End);
	}
	Route.Add(To);
	return Route;
}

void FVaesenNpcPaths::Follow(ACharacter& Character, TArray<FVector>& Route)
{
	if (Route.IsEmpty())
	{
		return;
	}

	FVector To = Route[0] - Character.GetActorLocation();
	To.Z = 0.0;
	// The last point is the spot itself; the ones before it only need passing.
	if (To.Size() <= (Route.Num() == 1 ? 40.0 : 70.0))
	{
		Route.RemoveAt(0);
		return;
	}

	// Its movement component turns it to where it goes, as fast as someone walking can.
	Character.AddMovementInput(To.GetSafeNormal(), 1.0f);
}
