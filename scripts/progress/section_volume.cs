//-----------------------------------------------------------------------------
// IDRSectionVolume: fits one oriented box (rotated about Z only) around a
// stream of road cross-sections. It builds the checkpoint box for one section.
//
// It works with any generator. The input is only the box axis ("from point a to
// point b") and then any number of cross-sections (center x/y, heading, width).
// Any road generator that can describe its road as cross-sections can use it.
//
// The box contains both edge points of every cross-section, plus padding:
//   - Lateral: $IDR::Checkpoint::Padding on each side. It must be at least the
//     diagonal of one brick cell. The brick grid fills every cell that a sample
//     point touches, so a brick can extend that far past the point.
//   - Each end: halfWidth * |sin(angle between the end heading and the box
//     axis)| + $IDR::StepLength + $IDR::Checkpoint::Padding. At a turn, the
//     next box has a different rotation. Without this extension, the outer
//     corner of the road between the two boxes would be in neither box.
//
// The code builds only one box at a time (road sampling is synchronous). Thus,
// plain $IDR::Volume::* globals hold the state.
//-----------------------------------------------------------------------------

function IDRSectionVolume::begin(%ax, %ay, %bx, %by)
{
	%dx = %bx - %ax;
	%dy = %by - %ay;
	if (%dx == 0 && %dy == 0)
		%yaw = 0.0;
	else
		%yaw = mAtan(%dy, %dx);

	$IDR::Volume::OriginX = %ax;
	$IDR::Volume::OriginY = %ay;
	$IDR::Volume::Yaw = %yaw;
	$IDR::Volume::Cos = mCos(%yaw);
	$IDR::Volume::Sin = mSin(%yaw);
	$IDR::Volume::Count = 0;
	$IDR::Volume::MinAlong = 0;
	$IDR::Volume::MaxAlong = 0;
	$IDR::Volume::MinAcross = 0;
	$IDR::Volume::MaxAcross = 0;
	$IDR::Volume::FirstPad = 0;
	$IDR::Volume::LastPad = 0;
}

// Returns the position of a world point in the box frame, as "along across".
function IDRSectionVolume::toLocal(%x, %y)
{
	%dx = %x - $IDR::Volume::OriginX;
	%dy = %y - $IDR::Volume::OriginY;
	%along = %dx * $IDR::Volume::Cos + %dy * $IDR::Volume::Sin;
	%across = -%dx * $IDR::Volume::Sin + %dy * $IDR::Volume::Cos;
	return %along SPC %across;
}

function IDRSectionVolume::addPoint(%x, %y)
{
	%local = IDRSectionVolume::toLocal(%x, %y);
	%along = getWord(%local, 0);
	%across = getWord(%local, 1);
	if ($IDR::Volume::Count == 0)
	{
		$IDR::Volume::MinAlong = %along;
		$IDR::Volume::MaxAlong = %along;
		$IDR::Volume::MinAcross = %across;
		$IDR::Volume::MaxAcross = %across;
	}
	else
	{
		$IDR::Volume::MinAlong = getMin($IDR::Volume::MinAlong, %along);
		$IDR::Volume::MaxAlong = getMax($IDR::Volume::MaxAlong, %along);
		$IDR::Volume::MinAcross = getMin($IDR::Volume::MinAcross, %across);
		$IDR::Volume::MaxAcross = getMax($IDR::Volume::MaxAcross, %across);
	}
	$IDR::Volume::Count++;
}

function IDRSectionVolume::addCrossSection(%x, %y, %heading, %width)
{
	%half = %width / 2.0;
	%isFirst = ($IDR::Volume::Count == 0);

	%left = IDRMath::pointAtOffset(%x, %y, %heading, %half);
	%right = IDRMath::pointAtOffset(%x, %y, %heading, -%half);
	IDRSectionVolume::addPoint(getWord(%left, 0), getWord(%left, 1));
	IDRSectionVolume::addPoint(getWord(%right, 0), getWord(%right, 1));

	// Calculate the end extension for a cross-section at this heading (see the
	// header).
	%pad = %half * mAbs(mSin(IDRMath::wrapAngle(%heading - $IDR::Volume::Yaw)));
	if (%isFirst)
		$IDR::Volume::FirstPad = %pad;
	$IDR::Volume::LastPad = %pad;
}

// Returns "cx cy yaw halfLen halfWid", or "" if the caller added no
// cross-section.
function IDRSectionVolume::finish()
{
	if ($IDR::Volume::Count == 0)
		return "";

	%endPad = $IDR::StepLength + $IDR::Checkpoint::Padding;
	%minAlong = $IDR::Volume::MinAlong - $IDR::Volume::FirstPad - %endPad;
	%maxAlong = $IDR::Volume::MaxAlong + $IDR::Volume::LastPad + %endPad;
	%minAcross = $IDR::Volume::MinAcross - $IDR::Checkpoint::Padding;
	%maxAcross = $IDR::Volume::MaxAcross + $IDR::Checkpoint::Padding;

	%midAlong = (%minAlong + %maxAlong) / 2.0;
	%midAcross = (%minAcross + %maxAcross) / 2.0;
	%cx = $IDR::Volume::OriginX + %midAlong * $IDR::Volume::Cos - %midAcross * $IDR::Volume::Sin;
	%cy = $IDR::Volume::OriginY + %midAlong * $IDR::Volume::Sin + %midAcross * $IDR::Volume::Cos;

	return %cx SPC %cy SPC $IDR::Volume::Yaw SPC ((%maxAlong - %minAlong) / 2.0) SPC ((%maxAcross - %minAcross) / 2.0);
}
