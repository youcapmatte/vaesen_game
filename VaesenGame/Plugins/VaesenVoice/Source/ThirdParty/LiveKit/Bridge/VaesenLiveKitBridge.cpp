// See VaesenLiveKitBridge.h. Everything of the LiveKit C++ SDK stays inside this file.

#include "VaesenLiveKitBridge.h"

#include <atomic>
#include <condition_variable>
#include <cstring>
#include <deque>
#include <functional>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

#include "livekit/livekit.h"

namespace
{
	// A voice starts playing once this much has arrived, so a late packet doesn't cause a gap straight away.
	constexpr int32_t VoicePrimeSamples = VLK_VOICE_SAMPLE_RATE * 60 / 1000;
	// More than this waiting to be played means the reader fell behind; the oldest sound is dropped to catch up.
	constexpr int32_t VoiceMaxSamples = VLK_VOICE_SAMPLE_RATE * 300 / 1000;

	/** One remote participant's voice: decoded by the SDK on its own thread, read by the game's audio thread. */
	struct FVoice
	{
		std::string TrackSid;
		std::shared_ptr<livekit::AudioStream> Stream;
		std::thread Reader;

		std::mutex Mutex;
		std::deque<int16_t> Samples;
		bool bPriming = true;

		void Push(const livekit::AudioFrame& Frame)
		{
			const int Channels = Frame.numChannels();
			const int Count = Frame.samplesPerChannel();
			const int Rate = Frame.sampleRate();
			const std::vector<int16_t>& Data = Frame.data();
			if (Channels <= 0 || Count <= 0 || Rate <= 0 || Data.size() < static_cast<size_t>(Channels) * Count)
			{
				return;
			}

			// To mono.
			Mono.resize(Count);
			for (int Index = 0; Index < Count; ++Index)
			{
				int32_t Sum = 0;
				for (int Channel = 0; Channel < Channels; ++Channel)
				{
					Sum += Data[static_cast<size_t>(Index) * Channels + Channel];
				}
				Mono[Index] = static_cast<int16_t>(Sum / Channels);
			}

			std::lock_guard<std::mutex> Lock(Mutex);
			if (Rate == VLK_VOICE_SAMPLE_RATE)
			{
				Samples.insert(Samples.end(), Mono.begin(), Mono.end());
			}
			else
			{
				// The SDK decodes to 48 kHz; this is only here so another rate is slightly rough instead of wrong.
				const int OutCount = static_cast<int>(static_cast<int64_t>(Count) * VLK_VOICE_SAMPLE_RATE / Rate);
				for (int Index = 0; Index < OutCount; ++Index)
				{
					const double Position = static_cast<double>(Index) * Rate / VLK_VOICE_SAMPLE_RATE;
					const int From = static_cast<int>(Position);
					const int To = From + 1 < Count ? From + 1 : From;
					const double Alpha = Position - From;
					Samples.push_back(static_cast<int16_t>(Mono[From] * (1.0 - Alpha) + Mono[To] * Alpha));
				}
			}

			if (static_cast<int32_t>(Samples.size()) > VoiceMaxSamples)
			{
				Samples.erase(Samples.begin(), Samples.end() - VoicePrimeSamples);
			}
		}

		int32_t Read(int16_t* Out, int32_t MaxSamples)
		{
			std::lock_guard<std::mutex> Lock(Mutex);
			const int32_t Available = static_cast<int32_t>(Samples.size());
			if (bPriming)
			{
				if (Available < VoicePrimeSamples)
				{
					return 0;
				}
				bPriming = false;
			}

			const int32_t Count = Available < MaxSamples ? Available : MaxSamples;
			std::copy(Samples.begin(), Samples.begin() + Count, Out);
			Samples.erase(Samples.begin(), Samples.begin() + Count);
			if (Samples.empty())
			{
				// Ran dry (they stopped talking, or the network hiccuped): build up a little again before playing.
				bPriming = true;
			}
			return Count;
		}

		void Stop()
		{
			if (Stream)
			{
				Stream->close();
			}
			if (Reader.joinable())
			{
				Reader.join();
			}
			Stream.reset();
		}

	private:
		std::vector<int16_t> Mono;
	};
}

struct VlkRoom final : public livekit::RoomDelegate
{
	VlkRoom()
	{
		Worker = std::thread([this] { RunWorker(); });
	}

	~VlkRoom() override
	{
		Disconnect();
		{
			std::lock_guard<std::mutex> Lock(WorkMutex);
			bWorkerRunning = false;
		}
		WorkSignal.notify_all();
		if (Worker.joinable())
		{
			Worker.join();
		}
	}

	bool Connect(const char* Url, const char* Token)
	{
		Disconnect();

		auto NewRoom = std::make_unique<livekit::Room>();
		NewRoom->setDelegate(this);
		livekit::RoomOptions Options;
		Options.auto_subscribe = true;
		if (!NewRoom->connect(Url ? Url : "", Token ? Token : "", Options))
		{
			NewRoom->setDelegate(nullptr);
			SetError("Could not connect to the voice server.");
			return false;
		}

		std::lock_guard<std::mutex> Lock(RoomMutex);
		Room = std::move(NewRoom);
		bConnected = true;
		return true;
	}

	void Disconnect()
	{
		StopMicrophone();

		std::unique_ptr<livekit::Room> OldRoom;
		{
			std::lock_guard<std::mutex> Lock(RoomMutex);
			OldRoom = std::move(Room);
			bConnected = false;
		}
		if (OldRoom)
		{
			OldRoom->setDelegate(nullptr);
			OldRoom->disconnect();
		}

		// Whatever the room's events queued is done before its voices go, so none starts after this.
		FlushWorker();
		std::unordered_map<std::string, std::shared_ptr<FVoice>> OldVoices;
		{
			std::lock_guard<std::mutex> Lock(StateMutex);
			OldVoices.swap(Voices);
		}
		for (auto& Voice : OldVoices)
		{
			Voice.second->Stop();
		}
		OldRoom.reset();
	}

	bool StartMicrophone(int32_t SampleRate)
	{
		StopMicrophone();
		if (SampleRate < 8000 || SampleRate % 100 != 0)
		{
			SetError("Unsupported microphone sample rate.");
			return false;
		}

		std::shared_ptr<livekit::LocalParticipant> Local;
		{
			std::lock_guard<std::mutex> Lock(RoomMutex);
			Local = Room ? Room->localParticipant().lock() : nullptr;
		}
		if (!Local)
		{
			SetError("Not connected.");
			return false;
		}

		// No queue in the source: this is live capture, handed over in exact 10 ms frames by the thread below.
		MicSource = std::make_shared<livekit::AudioSource>(SampleRate, 1, 0);
		MicTrack = Local->publishAudioTrack("microphone", MicSource, livekit::TrackSource::SOURCE_MICROPHONE);
		if (!MicTrack)
		{
			MicSource.reset();
			SetError("Could not publish the microphone.");
			return false;
		}

		MicFrameSamples = SampleRate / 100;
		MicSampleRate = SampleRate;
		{
			std::lock_guard<std::mutex> Lock(MicMutex);
			MicQueue.clear();
			bMicRunning = true;
		}
		MicThread = std::thread([this] { RunMicrophone(); });
		return true;
	}

	void StopMicrophone()
	{
		{
			std::lock_guard<std::mutex> Lock(MicMutex);
			bMicRunning = false;
		}
		MicSignal.notify_all();
		if (MicThread.joinable())
		{
			MicThread.join();
		}

		if (MicTrack)
		{
			std::shared_ptr<livekit::LocalParticipant> Local;
			{
				std::lock_guard<std::mutex> Lock(RoomMutex);
				Local = Room ? Room->localParticipant().lock() : nullptr;
			}
			if (Local)
			{
				try
				{
					Local->unpublishTrack(MicTrack->sid());
				}
				catch (...)
				{
				}
			}
		}
		MicTrack.reset();
		MicSource.reset();
	}

	void PushMicrophone(const int16_t* InSamples, int32_t Count)
	{
		{
			std::lock_guard<std::mutex> Lock(MicMutex);
			if (!bMicRunning)
			{
				return;
			}
			MicQueue.insert(MicQueue.end(), InSamples, InSamples + Count);
			// Half a second behind is too late to be worth sending.
			const size_t Limit = static_cast<size_t>(MicSampleRate / 2);
			if (MicQueue.size() > Limit)
			{
				MicQueue.erase(MicQueue.begin(), MicQueue.end() - Limit);
			}
		}
		MicSignal.notify_one();
	}

	int32_t ReadVoice(const char* Identity, int16_t* Out, int32_t MaxSamples)
	{
		std::shared_ptr<FVoice> Voice;
		{
			std::lock_guard<std::mutex> Lock(StateMutex);
			const auto Found = Voices.find(Identity);
			if (Found == Voices.end())
			{
				return 0;
			}
			Voice = Found->second;
		}
		return Voice->Read(Out, MaxSamples);
	}

	bool PollEvent(VlkEvent& Out)
	{
		std::lock_guard<std::mutex> Lock(StateMutex);
		if (Events.empty())
		{
			return false;
		}
		Out = Events.front();
		Events.pop_front();
		return true;
	}

	bool IsConnected()
	{
		std::lock_guard<std::mutex> Lock(RoomMutex);
		return bConnected;
	}

	void SetError(const std::string& Message)
	{
		std::lock_guard<std::mutex> Lock(StateMutex);
		LastError = Message;
	}

	std::string GetError()
	{
		std::lock_guard<std::mutex> Lock(StateMutex);
		return LastError;
	}

	// ---- livekit::RoomDelegate. Called on the SDK's event thread: only queue work here, never call back into the SDK.

	void onParticipantConnected(livekit::Room&, const livekit::ParticipantConnectedEvent& Event) override
	{
		if (Event.participant)
		{
			AddEvent(VLK_EVENT_PARTICIPANT_JOINED, Event.participant->identity());
		}
	}

	void onParticipantDisconnected(livekit::Room&, const livekit::ParticipantDisconnectedEvent& Event) override
	{
		if (Event.participant)
		{
			const std::string Identity = Event.participant->identity();
			Enqueue([this, Identity]
			{
				StopVoice(Identity, std::string());
				AddEvent(VLK_EVENT_PARTICIPANT_LEFT, Identity);
			});
		}
	}

	void onTrackSubscribed(livekit::Room&, const livekit::TrackSubscribedEvent& Event) override
	{
		if (!Event.track || !Event.participant || Event.track->kind() != livekit::TrackKind::KIND_AUDIO)
		{
			return;
		}
		const std::string Identity = Event.participant->identity();
		const std::shared_ptr<livekit::Track> Track = Event.track;
		Enqueue([this, Identity, Track] { StartVoice(Identity, Track); });
	}

	void onTrackUnsubscribed(livekit::Room&, const livekit::TrackUnsubscribedEvent& Event) override
	{
		if (!Event.track || !Event.participant || Event.track->kind() != livekit::TrackKind::KIND_AUDIO)
		{
			return;
		}
		const std::string Identity = Event.participant->identity();
		const std::string TrackSid = Event.track->sid();
		Enqueue([this, Identity, TrackSid] { StopVoice(Identity, TrackSid); });
	}

	void onDisconnected(livekit::Room&, const livekit::DisconnectedEvent&) override
	{
		{
			std::lock_guard<std::mutex> Lock(RoomMutex);
			bConnected = false;
		}
		AddEvent(VLK_EVENT_DISCONNECTED, std::string());
	}

	void onReconnecting(livekit::Room&, const livekit::ReconnectingEvent&) override
	{
		AddEvent(VLK_EVENT_RECONNECTING, std::string());
	}

	void onReconnected(livekit::Room&, const livekit::ReconnectedEvent&) override
	{
		AddEvent(VLK_EVENT_RECONNECTED, std::string());
	}

private:
	void AddEvent(VlkEventType Type, const std::string& Identity)
	{
		VlkEvent Event;
		Event.type = Type;
		std::memset(Event.identity, 0, sizeof(Event.identity));
		std::strncpy(Event.identity, Identity.c_str(), sizeof(Event.identity) - 1);

		std::lock_guard<std::mutex> Lock(StateMutex);
		Events.push_back(Event);
	}

	void StartVoice(const std::string& Identity, const std::shared_ptr<livekit::Track>& Track)
	{
		StopVoice(Identity, std::string());

		auto Voice = std::make_shared<FVoice>();
		Voice->TrackSid = Track->sid();
		try
		{
			livekit::AudioStream::Options Options;
			// If nothing reads for a while, keep only the newest half second.
			Options.capacity = 50;
			Voice->Stream = livekit::AudioStream::fromTrack(Track, Options);
		}
		catch (const std::exception& Error)
		{
			SetError(std::string("Could not open a voice: ") + Error.what());
			return;
		}
		if (!Voice->Stream)
		{
			return;
		}

		Voice->Reader = std::thread([Voice]
		{
			const std::shared_ptr<livekit::AudioStream> Stream = Voice->Stream;
			livekit::AudioFrameEvent Event;
			try
			{
				while (Stream && Stream->read(Event))
				{
					Voice->Push(Event.frame);
				}
			}
			catch (...)
			{
			}
		});

		{
			std::lock_guard<std::mutex> Lock(StateMutex);
			Voices[Identity] = Voice;
		}
		AddEvent(VLK_EVENT_VOICE_STARTED, Identity);
	}

	/** Stops Identity's voice; with a TrackSid, only if that's the track it comes from. */
	void StopVoice(const std::string& Identity, const std::string& TrackSid)
	{
		std::shared_ptr<FVoice> Voice;
		{
			std::lock_guard<std::mutex> Lock(StateMutex);
			const auto Found = Voices.find(Identity);
			if (Found == Voices.end() || (!TrackSid.empty() && Found->second->TrackSid != TrackSid))
			{
				return;
			}
			Voice = Found->second;
			Voices.erase(Found);
		}
		Voice->Stop();
		AddEvent(VLK_EVENT_VOICE_STOPPED, Identity);
	}

	void RunMicrophone()
	{
		std::vector<int16_t> Frame;
		for (;;)
		{
			{
				std::unique_lock<std::mutex> Lock(MicMutex);
				MicSignal.wait(Lock, [this] { return !bMicRunning || MicQueue.size() >= static_cast<size_t>(MicFrameSamples); });
				if (!bMicRunning)
				{
					return;
				}
				Frame.assign(MicQueue.begin(), MicQueue.begin() + MicFrameSamples);
				MicQueue.erase(MicQueue.begin(), MicQueue.begin() + MicFrameSamples);
			}

			try
			{
				MicSource->captureFrame(livekit::AudioFrame(Frame, MicSampleRate, 1, MicFrameSamples));
			}
			catch (...)
			{
				// A frame the SDK couldn't take in time is a frame lost; the next one may do better.
			}
		}
	}

	void Enqueue(std::function<void()> Task)
	{
		{
			std::lock_guard<std::mutex> Lock(WorkMutex);
			Work.push_back(std::move(Task));
		}
		WorkSignal.notify_all();
	}

	void RunWorker()
	{
		for (;;)
		{
			std::function<void()> Task;
			{
				std::unique_lock<std::mutex> Lock(WorkMutex);
				bWorkerBusy = false;
				WorkSignal.notify_all();
				WorkSignal.wait(Lock, [this] { return !bWorkerRunning || !Work.empty(); });
				if (Work.empty())
				{
					return;
				}
				Task = std::move(Work.front());
				Work.pop_front();
				bWorkerBusy = true;
			}

			try
			{
				Task();
			}
			catch (...)
			{
			}
		}
	}

	void FlushWorker()
	{
		if (std::this_thread::get_id() == Worker.get_id())
		{
			return;
		}
		std::unique_lock<std::mutex> Lock(WorkMutex);
		WorkSignal.wait(Lock, [this] { return Work.empty() && !bWorkerBusy; });
	}

	std::mutex RoomMutex;
	std::unique_ptr<livekit::Room> Room;
	bool bConnected = false;

	std::mutex StateMutex;
	std::unordered_map<std::string, std::shared_ptr<FVoice>> Voices;
	std::deque<VlkEvent> Events;
	std::string LastError;

	std::mutex MicMutex;
	std::condition_variable MicSignal;
	std::deque<int16_t> MicQueue;
	std::thread MicThread;
	bool bMicRunning = false;
	int32_t MicSampleRate = 48000;
	int32_t MicFrameSamples = 480;
	std::shared_ptr<livekit::AudioSource> MicSource;
	std::shared_ptr<livekit::LocalAudioTrack> MicTrack;

	std::mutex WorkMutex;
	std::condition_variable WorkSignal;
	std::deque<std::function<void()>> Work;
	std::thread Worker;
	bool bWorkerRunning = true;
	bool bWorkerBusy = false;
};

// ---- The C interface. No exception leaves this DLL.

#define VLK_GUARD(Room, Fallback, Body) \
	if (!(Room)) { return Fallback; } \
	try { Body } \
	catch (const std::exception& Error) { (Room)->SetError(Error.what()); return Fallback; } \
	catch (...) { (Room)->SetError("Unknown error."); return Fallback; }

int32_t vlk_initialize(void)
{
	static std::once_flag Once;
	static bool bOk = false;
	std::call_once(Once, []
	{
		try
		{
			livekit::initialize(livekit::LogLevel::Warn);
			bOk = true;
		}
		catch (...)
		{
			bOk = false;
		}
	});
	return bOk ? 1 : 0;
}

const char* vlk_sdk_version(void)
{
	return LIVEKIT_BUILD_VERSION;
}

VlkRoom* vlk_room_create(void)
{
	try
	{
		return new VlkRoom();
	}
	catch (...)
	{
		return nullptr;
	}
}

void vlk_room_destroy(VlkRoom* room)
{
	try
	{
		delete room;
	}
	catch (...)
	{
	}
}

int32_t vlk_room_connect(VlkRoom* room, const char* url, const char* token)
{
	VLK_GUARD(room, 0, return room->Connect(url, token) ? 1 : 0;)
}

void vlk_room_disconnect(VlkRoom* room)
{
	VLK_GUARD(room, , room->Disconnect();)
}

int32_t vlk_room_is_connected(VlkRoom* room)
{
	VLK_GUARD(room, 0, return room->IsConnected() ? 1 : 0;)
}

int32_t vlk_room_last_error(VlkRoom* room, char* buffer, int32_t buffer_size)
{
	if (!room || !buffer || buffer_size <= 0)
	{
		return 0;
	}
	try
	{
		const std::string Error = room->GetError();
		const int32_t Length = static_cast<int32_t>(Error.size()) < buffer_size - 1 ? static_cast<int32_t>(Error.size()) : buffer_size - 1;
		std::memcpy(buffer, Error.data(), Length);
		buffer[Length] = 0;
		return Length;
	}
	catch (...)
	{
		buffer[0] = 0;
		return 0;
	}
}

int32_t vlk_room_poll_event(VlkRoom* room, VlkEvent* out_event)
{
	if (!out_event)
	{
		return 0;
	}
	VLK_GUARD(room, 0, return room->PollEvent(*out_event) ? 1 : 0;)
}

int32_t vlk_room_start_microphone(VlkRoom* room, int32_t sample_rate)
{
	VLK_GUARD(room, 0, return room->StartMicrophone(sample_rate) ? 1 : 0;)
}

void vlk_room_stop_microphone(VlkRoom* room)
{
	VLK_GUARD(room, , room->StopMicrophone();)
}

void vlk_room_push_microphone(VlkRoom* room, const int16_t* samples, int32_t num_samples)
{
	if (!samples || num_samples <= 0)
	{
		return;
	}
	VLK_GUARD(room, , room->PushMicrophone(samples, num_samples);)
}

int32_t vlk_room_read_voice(VlkRoom* room, const char* identity, int16_t* out_samples, int32_t max_samples)
{
	if (!identity || !out_samples || max_samples <= 0)
	{
		return 0;
	}
	VLK_GUARD(room, 0, return room->ReadVoice(identity, out_samples, max_samples);)
}
